using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tiie.Aplicacion.Horarios;
using Tiie.Aplicacion.Seguridad;
using Tiie.Dominio.Agenda;
using Tiie.Integracion.Tests.Infraestructura;

namespace Tiie.Integracion.Tests.Agenda;

/// <summary>Generación de cupos desde la plantilla (docs/03#generación-de-cupos).</summary>
public sealed class GeneradorCuposTests(FabricaTiie fabrica) : PruebaIntegracion(fabrica)
{
    private static readonly TimeOnly Nueve = new(9, 0);
    private static readonly TimeOnly Diez = new(10, 0);

    private Task<List<Cupo>> CuposAsync(int ofertaId) =>
        ConDbAsync(db => db.Cupos.AsNoTracking().Where(c => c.OfertaId == ofertaId).OrderBy(c => c.Fecha).ThenBy(c => c.Hora).ToListAsync());

    private Task CambiarPlantillaAsync(int ofertaId, params (DayOfWeek Dia, TimeOnly Hora, byte Turnos)[] filas) =>
        ConDbAsync(async db =>
        {
            await db.Plantillas.Where(p => p.OfertaId == ofertaId).ExecuteDeleteAsync();
            db.Plantillas.AddRange(filas.Select(f => new PlantillaHorario { OfertaId = ofertaId, DiaSemana = f.Dia, Hora = f.Hora, Turnos = f.Turnos }));
            await db.SaveChangesAsync();
        });

    [Fact]
    public async Task RN04_genera_un_cupo_por_hora_de_la_plantilla_de_manana_al_final_de_la_ventana()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 14);

        var resumen = await GenerarCuposAsync(oferta.OfertaId);

        var cupos = await CuposAsync(oferta.OfertaId);
        resumen.CuposCreados.ShouldBe(20);                                  // 10 días hábiles × 2 horas
        cupos.Count.ShouldBe(20);
        cupos.Min(c => c.Fecha).ShouldBe(Hoy.AddDays(1));
        cupos.Max(c => c.Fecha).ShouldBe(Hoy.AddDays(14));
        cupos.ShouldAllBe(c => c.Capacidad == 2 && c.Ocupados == 0 && !c.Cerrado);
    }

    [Fact]
    public async Task RN06_sin_filas_de_domingo_ni_sabado_esos_dias_no_tienen_cupos()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 14);

        await GenerarCuposAsync(oferta.OfertaId);

        (await CuposAsync(oferta.OfertaId)).ShouldAllBe(c => c.Fecha.DayOfWeek != DayOfWeek.Sunday && c.Fecha.DayOfWeek != DayOfWeek.Saturday);
    }

    [Fact]
    public async Task La_generacion_es_idempotente()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 14);
        await GenerarCuposAsync(oferta.OfertaId);
        var antes = await CuposAsync(oferta.OfertaId);

        var segunda = await GenerarCuposAsync(oferta.OfertaId);

        segunda.ShouldBe(ResumenGeneracion.Vacio);
        (await CuposAsync(oferta.OfertaId)).Select(c => (c.CupoId, c.Capacidad, c.Cerrado))
            .ShouldBe(antes.Select(c => (c.CupoId, c.Capacidad, c.Cerrado)));
    }

    [Fact]
    public async Task RN02_al_bajar_los_turnos_un_cupo_con_citas_conserva_capacidad_para_ellas()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7, plantilla: Laborables([Nueve], 4));
        await GenerarCuposAsync(oferta.OfertaId);
        var conCitas = (await CuposAsync(oferta.OfertaId)).First();
        await ConDbAsync(db => db.Cupos.Where(c => c.CupoId == conCitas.CupoId).ExecuteUpdateAsync(s => s.SetProperty(c => c.Ocupados, (short)3)));

        await CambiarPlantillaAsync(oferta.OfertaId, [.. Laborables([Nueve], 2)]);
        var resumen = await GenerarCuposAsync(oferta.OfertaId);

        var cupos = await CuposAsync(oferta.OfertaId);
        cupos.Single(c => c.CupoId == conCitas.CupoId).Capacidad.ShouldBe((short)3);
        cupos.Where(c => c.CupoId != conCitas.CupoId).ShouldAllBe(c => c.Capacidad == 2);
        resumen.CuposConCitasSinCambio.ShouldBe(1);
        resumen.CuposActualizados.ShouldBe(cupos.Count);
    }

    [Fact]
    public async Task RN04_una_hora_que_sale_de_la_plantilla_se_borra_y_si_tiene_citas_se_cierra()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        var conCita = (await CuposAsync(oferta.OfertaId)).First(c => c.Hora == Diez);
        await ConDbAsync(db => db.Cupos.Where(c => c.CupoId == conCita.CupoId).ExecuteUpdateAsync(s => s.SetProperty(c => c.Ocupados, (short)1)));

        await CambiarPlantillaAsync(oferta.OfertaId, [.. Laborables([Nueve], 2)]);
        var resumen = await GenerarCuposAsync(oferta.OfertaId);

        var cupos = await CuposAsync(oferta.OfertaId);
        cupos.Where(c => c.Hora == Diez).Select(c => c.CupoId).ShouldBe([conCita.CupoId]);
        cupos.Single(c => c.CupoId == conCita.CupoId).Cerrado.ShouldBeTrue();
        resumen.CuposEliminados.ShouldBe(4);                                 // 5 días hábiles − 1 con cita
        resumen.CuposConCitasSinCambio.ShouldBe(1);
    }

    [Fact]
    public async Task RN04_una_hora_que_sale_de_la_plantilla_con_solo_citas_canceladas_se_cierra_en_lugar_de_borrarse()
    {
        // Cancelar baja Ocupados a 0, pero la cita sigue apuntando al cupo: borrarlo violaría la llave foránea.
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        var cupo = (await CuposAsync(oferta.OfertaId)).First(c => c.Hora == Diez);
        using var cliente = Fabrica.CrearCliente();
        (await ReservarAsync(cliente, Solicitud(cupo.CupoId, GeneradorCurp.Valida(1)))).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await cliente.PostAsync("/api/mi-cita/cancelacion", new { motivo = "Ya no puedo ir" })).StatusCode.ShouldBe(HttpStatusCode.OK);

        await CambiarPlantillaAsync(oferta.OfertaId, [.. Laborables([Nueve], 2)]);
        var resumen = await GenerarCuposAsync(oferta.OfertaId);

        var conHistorial = await LeerCupoAsync(cupo.CupoId);
        (conHistorial.Ocupados, conHistorial.Cerrado).ShouldBe(((short)0, true));
        resumen.CuposEliminados.ShouldBe(4);                                 // 5 días hábiles − 1 con historial
        (await GenerarCuposAsync(oferta.OfertaId)).ShouldBe(ResumenGeneracion.Vacio);
    }

    [Fact]
    public async Task RN04_si_falla_una_oferta_las_demas_se_generan_y_el_proceso_reporta_el_error()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var falla = await OfertaAsync(diasVentana: 7);
        var sana = await OfertaAsync(diasVentana: 7);
        // Una restricción de prueba hace fallar los INSERT de una sola oferta (un disparador no sirve: EF usa OUTPUT).
        var restriccion = string.Create(CultureInfo.InvariantCulture,
            $"ALTER TABLE dbo.Cupo WITH NOCHECK ADD CONSTRAINT CK_PruebaFallaCupo CHECK (OfertaId <> {falla.OfertaId})");
        await ConDbAsync(db => db.Database.ExecuteSqlRawAsync(restriccion));
        try
        {
            var error = await Should.ThrowAsync<GeneracionIncompletaException>(
                ConServiciosAsync(s => s.GetRequiredService<GeneradorCupos>().GenerarTodasAsync(CancellationToken.None)));

            error.OfertasFallidas.ShouldBe([falla.OfertaId]);
            (await CuposAsync(sana.OfertaId)).Count.ShouldBe(10);            // 5 días hábiles × 2 horas
            (await CuposAsync(falla.OfertaId)).ShouldBeEmpty();
        }
        finally
        {
            await ConDbAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.Cupo DROP CONSTRAINT IF EXISTS CK_PruebaFallaCupo"));
        }
    }

    [Fact]
    public async Task RN04_si_la_hora_vuelve_a_la_plantilla_se_reabren_solo_los_cupos_que_cerro_la_plantilla()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        var diez = (await CuposAsync(oferta.OfertaId)).Where(c => c.Hora == Diez).ToList();
        var (conCita, aMano, enBloqueo) = (diez[0].CupoId, diez[1].CupoId, diez[2].CupoId);
        await ConDbAsync(db => db.Cupos.Where(c => c.CupoId == conCita || c.CupoId == enBloqueo)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Ocupados, (short)1)));
        await CerrarAManoAsync(oferta, aMano);
        await CambiarPlantillaAsync(oferta.OfertaId, [.. Laborables([Nueve], 2)]);
        await GenerarCuposAsync(oferta.OfertaId);
        await BloquearAsync(oferta, diez[2].Fecha);

        await CambiarPlantillaAsync(oferta.OfertaId, [.. Laborables([Nueve, Diez], 2)]);
        await GenerarCuposAsync(oferta.OfertaId);

        (await LeerCupoAsync(conCita)).Cerrado.ShouldBeFalse();
        (await LeerCupoAsync(aMano)).Cerrado.ShouldBeTrue();
        (await LeerCupoAsync(enBloqueo)).Cerrado.ShouldBeTrue();
        (await GenerarCuposAsync(oferta.OfertaId)).ShouldBe(ResumenGeneracion.Vacio);
    }

    private async Task CerrarAManoAsync(OfertaPrueba oferta, int cupoId)
    {
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        var version = (await supervisor.Http.GetFromJsonAsync<List<CupoAdmin>>($"/api/admin/ofertas/{oferta.OfertaId}/cupos", ClienteTiie.Json))!
            .Single(c => c.CupoId == cupoId).Version;
        (await supervisor.Http.PatchAsJsonAsync($"/api/admin/cupos/{cupoId}", new { cerrado = true, version }, ClienteTiie.Json))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private async Task BloquearAsync(OfertaPrueba oferta, DateOnly fecha)
    {
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        (await supervisor.PostAsync("/api/admin/bloqueos", new { desde = fecha, hasta = fecha, moduloId = oferta.ModuloId, motivo = "Obra" }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task RN07_los_cupos_nuevos_dentro_de_un_bloqueo_nacen_cerrados()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        var admin = await UsuarioAsync(Roles.Administrador);
        await ConDbAsync(async db =>
        {
            db.Bloqueos.Add(new Bloqueo { Desde = Hoy.AddDays(2), Hasta = Hoy.AddDays(3), ModuloId = oferta.ModuloId, Motivo = "Mantenimiento", CreadoPor = admin.Id });
            await db.SaveChangesAsync();
        });

        await GenerarCuposAsync(oferta.OfertaId);

        var cupos = await CuposAsync(oferta.OfertaId);
        cupos.Where(c => c.Fecha >= Hoy.AddDays(2) && c.Fecha <= Hoy.AddDays(3)).ShouldAllBe(c => c.Cerrado);
        cupos.Where(c => c.Fecha < Hoy.AddDays(2) || c.Fecha > Hoy.AddDays(3)).ShouldAllBe(c => !c.Cerrado);
    }

    [Fact]
    public async Task Los_cupos_de_hoy_y_de_fechas_pasadas_nunca_se_modifican()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        var hoy = await CupoAsync(oferta.OfertaId, Hoy, new TimeOnly(15, 0), capacidad: 9);
        var ayer = await CupoAsync(oferta.OfertaId, Hoy.AddDays(-1), new TimeOnly(15, 0), capacidad: 9);

        await GenerarCuposAsync(oferta.OfertaId);

        (await LeerCupoAsync(hoy)).Capacidad.ShouldBe((short)9);
        (await LeerCupoAsync(ayer)).Capacidad.ShouldBe((short)9);
    }
}
