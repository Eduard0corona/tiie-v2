using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tiie.Aplicacion.Horarios;
using Tiie.Aplicacion.Publico;
using Tiie.Aplicacion.Seguridad;
using Tiie.Dominio.Agenda;
using Tiie.Dominio.Citas;
using Tiie.Dominio.Errores;
using Tiie.Dominio.Notificaciones;
using Tiie.Integracion.Tests.Infraestructura;

namespace Tiie.Integracion.Tests.Panel;

/// <summary>Plantillas, ajuste de cupos y bloqueos (RF-14, RF-15, RN-07, RN-08).</summary>
public sealed class HorariosPanelTests(FabricaTiie fabrica) : PruebaIntegracion(fabrica)
{
    private static readonly DateOnly Jueves = new(2026, 11, 5);

    [Fact]
    public async Task RF14_guardar_la_plantilla_regenera_los_cupos_y_la_disponibilidad_publica_cambia()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7, plantilla: []);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        using var publico = Fabrica.CrearCliente();
        var antes = await publico.Http.GetFromJsonAsync<DisponibilidadOferta>($"/api/publico/ofertas/{oferta.OfertaId}/disponibilidad", ClienteTiie.Json);

        var resumen = await (await supervisor.Http.PutAsJsonAsync($"/api/admin/ofertas/{oferta.OfertaId}/plantilla", new
        {
            dias = new object[]
            {
                new { diaSemana = 4, horas = new[] { new { hora = "08:00", turnos = 4 }, new { hora = "08:30", turnos = 4 } } },
                new { diaSemana = 6, horas = new[] { new { hora = "09:00", turnos = 3 } } },
            },
        }, ClienteTiie.Json)).LeerAsync<ResumenGeneracion>();
        var plantilla = await supervisor.Http.GetFromJsonAsync<PlantillaSemanal>($"/api/admin/ofertas/{oferta.OfertaId}/plantilla", ClienteTiie.Json);
        var despues = await publico.Http.GetFromJsonAsync<DisponibilidadOferta>($"/api/publico/ofertas/{oferta.OfertaId}/disponibilidad", ClienteTiie.Json);

        resumen.ShouldBe(new ResumenGeneracion(3, 0, 0, 0));                  // jueves 2 horas y sábado 1
        plantilla!.Dias.Select(d => d.DiaSemana).ShouldBe([(byte)4, (byte)6]);
        antes!.Dias.ShouldAllBe(d => d.Estado == EstadoDia.SinServicio);
        despues!.Dias.Single(d => d.Fecha == Jueves).ShouldBe(new DiaDisponible(Jueves, EstadoDia.Alta, 8, 8, null));
        (await ConDbAsync(db => db.Auditorias.CountAsync(a => a.Accion == "Plantilla.Guardar"))).ShouldBe(1);
    }

    [Fact]
    public async Task RF14_una_hora_repetida_en_el_mismo_dia_responde_Validacion_y_el_capturista_no_puede_guardar()
    {
        var oferta = await OfertaAsync();
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        using var capturista = await ClienteComoAsync(Roles.Capturista, oferta.ModuloId);
        var plantilla = new { dias = new[] { new { diaSemana = 1, horas = new[] { new { hora = "08:00", turnos = 1 }, new { hora = "08:00", turnos = 2 } } } } };

        (await (await supervisor.Http.PutAsJsonAsync($"/api/admin/ofertas/{oferta.OfertaId}/plantilla", plantilla, ClienteTiie.Json)).CodigoAsync())
            .ShouldBe(nameof(CodigoError.Validacion));
        (await capturista.Http.PutAsJsonAsync($"/api/admin/ofertas/{oferta.OfertaId}/plantilla", plantilla, ClienteTiie.Json)).StatusCode
            .ShouldBe(HttpStatusCode.Forbidden);
        (await capturista.GetAsync($"/api/admin/ofertas/{oferta.OfertaId}/plantilla")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RN02_la_capacidad_de_un_cupo_no_baja_de_los_lugares_ocupados_y_exige_la_version_vigente()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync();
        var cupoId = await CupoAsync(oferta.OfertaId, Jueves, new TimeOnly(10, 0), capacidad: 3);
        await ConDbAsync(db => db.Cupos.Where(c => c.CupoId == cupoId).ExecuteUpdateAsync(s => s.SetProperty(c => c.Ocupados, (short)2)));
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        var cupo = (await supervisor.Http.GetFromJsonAsync<List<CupoAdmin>>($"/api/admin/ofertas/{oferta.OfertaId}/cupos", ClienteTiie.Json))!.Single();

        var menor = await supervisor.Http.PatchAsJsonAsync($"/api/admin/cupos/{cupoId}", new { capacidad = (short)1, version = cupo.Version }, ClienteTiie.Json);
        var valido = await supervisor.Http.PatchAsJsonAsync($"/api/admin/cupos/{cupoId}", new { capacidad = (short)5, cerrado = true, version = cupo.Version }, ClienteTiie.Json);
        var viejo = await supervisor.Http.PatchAsJsonAsync($"/api/admin/cupos/{cupoId}", new { capacidad = (short)6, version = cupo.Version }, ClienteTiie.Json);

        (await menor.ProblemaAsync()).GetProperty("errors").GetProperty("capacidad")[0].GetString()!.ShouldContain("2 lugares ocupados");
        var ajustado = await valido.LeerAsync<CupoAdmin>();
        (ajustado.Capacidad, ajustado.Ocupados, ajustado.Cerrado).ShouldBe(((short)5, (short)2, true));
        (await viejo.CodigoAsync()).ShouldBe(nameof(CodigoError.Conflicto));
    }

    [Fact]
    public async Task Guardar_un_ajuste_no_cambia_un_cupo_de_un_dia_pasado_pero_si_uno_de_hoy()
    {
        FijarReloj(Jueves, new TimeOnly(8, 0));
        var oferta = await OfertaAsync();
        var ayer = await CupoAsync(oferta.OfertaId, Jueves.AddDays(-1), new TimeOnly(10, 0), capacidad: 3);
        var hoy = await CupoAsync(oferta.OfertaId, Jueves, new TimeOnly(10, 0), capacidad: 3);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        var cupos = (await supervisor.Http.GetFromJsonAsync<List<CupoAdmin>>(
            $"/api/admin/ofertas/{oferta.OfertaId}/cupos?desde=2026-11-04&hasta=2026-11-05", ClienteTiie.Json))!;
        var cupoDeAyer = cupos.Single(c => c.CupoId == ayer);
        var cupoDeHoy = cupos.Single(c => c.CupoId == hoy);

        // La capacidad de un día pasado cuenta en el reporte de ocupación: ya no se ajusta.
        var pasado = await AjustarAsync(supervisor, cupoDeAyer, new { capacidad = (short)5, cerrado = true, version = cupoDeAyer.Version });
        var deHoy = await AjustarAsync(supervisor, cupoDeHoy, new { capacidad = (short)5, cerrado = true, version = cupoDeHoy.Version });

        pasado.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await pasado.ProblemaAsync()).GetProperty("errors").GetProperty("fecha")[0].GetString()
            .ShouldBe("Un cupo de un día pasado ya no se puede ajustar.");
        var sinCambio = await LeerCupoAsync(ayer);
        (sinCambio.Capacidad, sinCambio.Cerrado, sinCambio.CierreManual, sinCambio.CapacidadManual).ShouldBe(((short)3, false, false, false));
        deHoy.StatusCode.ShouldBe(HttpStatusCode.OK);
        ((await LeerCupoAsync(hoy)).Capacidad, (await LeerCupoAsync(hoy)).Cerrado).ShouldBe(((short)5, true));
    }

    [Fact]
    public async Task RN08_un_dia_inhabil_general_solo_lo_crea_el_administrador()
    {
        var oferta = await OfertaAsync();
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        using var admin = await ClienteComoAsync(Roles.Administrador);
        var general = new { desde = "2026-12-12", hasta = "2026-12-12", motivo = "Día inhábil" };

        (await (await supervisor.PostAsync("/api/admin/bloqueos", general)).CodigoAsync()).ShouldBe(nameof(CodigoError.Prohibido));
        (await admin.PostAsync("/api/admin/bloqueos", general)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await supervisor.PostAsync("/api/admin/bloqueos", new { desde = "2026-12-13", hasta = "2026-12-14", moduloId = oferta.ModuloId, motivo = "Fumigación" }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task RF15_un_bloqueo_cierra_cupos_lista_las_citas_afectadas_y_puede_cancelarlas_con_aviso()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        var cupoJueves = await ConDbAsync(db => db.Cupos.Where(c => c.Fecha == Jueves && c.Hora == new TimeOnly(9, 0)).Select(c => c.CupoId).SingleAsync());
        using (var publico = Fabrica.CrearCliente())
            (await ReservarAsync(publico, Solicitud(cupoJueves, GeneradorCurp.Valida(1)))).StatusCode.ShouldBe(HttpStatusCode.Created);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);

        var creado = await (await supervisor.PostAsync("/api/admin/bloqueos",
            new { desde = "2026-11-05", hasta = "2026-11-06", moduloId = oferta.ModuloId, motivo = "Mantenimiento" })).LeerAsync<BloqueoCreado>();

        creado.CuposCerrados.ShouldBe(4);
        creado.CitasAfectadas.Single().Fecha.ShouldBe(Jueves);
        (await ConDbAsync(db => db.Citas.SingleAsync())).Estado.ShouldBe(EstadoCita.Agendada);   // crear no cancela

        var canceladas = await (await supervisor.PostAsync($"/api/admin/bloqueos/{creado.BloqueoId}/cancelacion-citas", new { motivo = "Mantenimiento" }))
            .LeerAsync<CitasCanceladasPorBloqueo>();
        canceladas.CitasCanceladas.ShouldBe(1);
        (await ConDbAsync(db => db.Citas.SingleAsync())).Estado.ShouldBe(EstadoCita.Cancelada);
        (await ConDbAsync(db => db.Notificaciones.CountAsync(n => n.Tipo == TipoNotificacion.CierrePorBloqueo))).ShouldBe(1);
        (await LeerCupoAsync(cupoJueves)).Ocupados.ShouldBe((short)0);
    }

    [Fact]
    public async Task RN07_eliminar_un_bloqueo_reabre_solo_los_cupos_que_no_cubre_otro_bloqueo()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var admin = await ClienteComoAsync(Roles.Administrador);
        var modulo = await (await admin.PostAsync("/api/admin/bloqueos", new { desde = "2026-11-03", hasta = "2026-11-05", moduloId = oferta.ModuloId, motivo = "Obra" }))
            .LeerAsync<BloqueoCreado>();
        await admin.PostAsync("/api/admin/bloqueos", new { desde = "2026-11-05", hasta = "2026-11-05", motivo = "Día inhábil" });

        (await admin.Http.DeleteAsync(new Uri($"/api/admin/bloqueos/{modulo.BloqueoId}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var cerrados = await ConDbAsync(db => db.Cupos.Where(c => c.Cerrado).Select(c => c.Fecha).Distinct().ToListAsync());
        cerrados.ShouldBe([Jueves]);
    }

    [Fact]
    public async Task RN07_un_bloqueo_de_hoy_no_lista_ni_cancela_las_citas_cuya_hora_ya_paso()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        var cupos = await ConDbAsync(db => db.Cupos.Where(c => c.Fecha == Manana).OrderBy(c => c.Hora).Select(c => c.CupoId).ToListAsync());
        for (var i = 0; i < cupos.Count; i++)
        {
            using var publico = Fabrica.CrearCliente();
            (await ReservarAsync(publico, Solicitud(cupos[i], GeneradorCurp.Valida(i + 1)))).StatusCode.ShouldBe(HttpStatusCode.Created);
        }
        FijarReloj(Manana, new TimeOnly(9, 30));                            // la cita de las 9:00 ya pasó; la de las 10:00 no
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);

        var creado = await (await supervisor.PostAsync("/api/admin/bloqueos",
            new { desde = Manana, hasta = Manana, moduloId = oferta.ModuloId, motivo = "Falla eléctrica" })).LeerAsync<BloqueoCreado>();
        var canceladas = await (await supervisor.PostAsync($"/api/admin/bloqueos/{creado.BloqueoId}/cancelacion-citas", new { motivo = "Falla eléctrica" }))
            .LeerAsync<CitasCanceladasPorBloqueo>();

        creado.CitasAfectadas.Select(c => c.Hora).ShouldBe([new TimeOnly(10, 0)]);
        canceladas.CitasCanceladas.ShouldBe(1);
        var estados = await ConDbAsync(db => db.Citas.OrderBy(c => c.Cupo.Hora).Select(c => c.Estado).ToListAsync());
        estados.ShouldBe([EstadoCita.Agendada, EstadoCita.Cancelada]);     // la de las 9:00 queda para registrar asistencia
        (await ConDbAsync(db => db.Notificaciones.CountAsync(n => n.Tipo == TipoNotificacion.CierrePorBloqueo))).ShouldBe(1);
    }

    /// <summary>Plantilla de lunes a viernes con las horas indicadas, como la manda el panel.</summary>
    private static object PlantillaLaborable(byte turnos, params string[] horas) => new
    {
        dias = Enumerable.Range(1, 5).Select(d => new { diaSemana = d, horas = horas.Select(h => new { hora = h, turnos }) }),
    };

    private static async Task<CupoAdmin> CupoDelPanelAsync(ClienteTiie cliente, int ofertaId, DateOnly fecha, TimeOnly hora) =>
        (await cliente.Http.GetFromJsonAsync<List<CupoAdmin>>($"/api/admin/ofertas/{ofertaId}/cupos", ClienteTiie.Json))!
            .Single(c => c.Fecha == fecha && c.Hora == hora);

    [Fact]
    public async Task RN07_eliminar_un_bloqueo_no_reabre_un_cupo_que_el_personal_cerro_a_mano()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        var manual = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0));
        (await supervisor.Http.PatchAsJsonAsync($"/api/admin/cupos/{manual.CupoId}", new { cerrado = true, version = manual.Version }, ClienteTiie.Json))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        var bloqueo = await (await supervisor.PostAsync("/api/admin/bloqueos",
            new { desde = "2026-11-05", hasta = "2026-11-05", moduloId = oferta.ModuloId, motivo = "Obra" })).LeerAsync<BloqueoCreado>();

        (await supervisor.Http.DeleteAsync(new Uri($"/api/admin/bloqueos/{bloqueo.BloqueoId}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var jueves = await ConDbAsync(db => db.Cupos.AsNoTracking().Where(c => c.Fecha == Jueves).ToListAsync());
        jueves.Single(c => c.CupoId == manual.CupoId).Cerrado.ShouldBeTrue();
        jueves.Where(c => c.CupoId != manual.CupoId).ShouldAllBe(c => !c.Cerrado);
    }

    [Fact]
    public async Task RN07_eliminar_un_bloqueo_no_reabre_un_cupo_cuya_hora_salio_de_la_plantilla()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        var conCita = await ConDbAsync(db => db.Cupos.Where(c => c.Fecha == Jueves && c.Hora == new TimeOnly(10, 0)).Select(c => c.CupoId).SingleAsync());
        await ConDbAsync(db => db.Cupos.Where(c => c.CupoId == conCita).ExecuteUpdateAsync(s => s.SetProperty(c => c.Ocupados, (short)1)));
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        (await supervisor.Http.PutAsJsonAsync($"/api/admin/ofertas/{oferta.OfertaId}/plantilla", PlantillaLaborable(2, "09:00"), ClienteTiie.Json))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        var bloqueo = await (await supervisor.PostAsync("/api/admin/bloqueos",
            new { desde = "2026-11-05", hasta = "2026-11-05", moduloId = oferta.ModuloId, motivo = "Obra" })).LeerAsync<BloqueoCreado>();

        (await supervisor.Http.DeleteAsync(new Uri($"/api/admin/bloqueos/{bloqueo.BloqueoId}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var jueves = await ConDbAsync(db => db.Cupos.AsNoTracking().Where(c => c.Fecha == Jueves).ToListAsync());
        jueves.Single(c => c.CupoId == conCita).Cerrado.ShouldBeTrue();
        jueves.Single(c => c.Hora == new TimeOnly(9, 0)).Cerrado.ShouldBeFalse();
    }

    [Fact]
    public async Task RN04_cambiar_la_plantilla_no_revierte_la_capacidad_que_el_personal_ajusto_a_mano()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        var ajustado = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0));
        (await supervisor.Http.PatchAsJsonAsync($"/api/admin/cupos/{ajustado.CupoId}", new { capacidad = (short)5, version = ajustado.Version }, ClienteTiie.Json))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        (await supervisor.Http.PutAsJsonAsync($"/api/admin/ofertas/{oferta.OfertaId}/plantilla", PlantillaLaborable(3, "09:00", "10:00"), ClienteTiie.Json))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        await GenerarCuposAsync(oferta.OfertaId);                            // la generación nocturna tampoco la revierte

        var cupos = await ConDbAsync(db => db.Cupos.AsNoTracking().Where(c => c.OfertaId == oferta.OfertaId).ToListAsync());
        cupos.Single(c => c.CupoId == ajustado.CupoId).Capacidad.ShouldBe((short)5);
        cupos.Where(c => c.CupoId != ajustado.CupoId).ShouldAllBe(c => c.Capacidad == 3);
    }

    [Fact]
    public async Task RN07_crear_un_bloqueo_sobrevive_al_reintento_por_una_falla_transitoria()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        Fabrica.Fallas.FallarUnaVezAlConfirmar<Bloqueo>();

        var respuesta = await supervisor.PostAsync("/api/admin/bloqueos",
            new { desde = "2026-11-05", hasta = "2026-11-05", moduloId = oferta.ModuloId, motivo = "Obra" });

        Fabrica.Fallas.Provocadas.ShouldBe(1);
        respuesta.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await respuesta.LeerAsync<BloqueoCreado>()).CuposCerrados.ShouldBe(2);
        (await ConDbAsync(db => db.Bloqueos.CountAsync())).ShouldBe(1);
    }

    [Fact]
    public async Task RF14_guardar_la_plantilla_sobrevive_al_reintento_por_una_falla_transitoria()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        Fabrica.Fallas.FallarUnaVezAlConfirmar<PlantillaHorario>();

        var respuesta = await supervisor.Http.PutAsJsonAsync($"/api/admin/ofertas/{oferta.OfertaId}/plantilla", PlantillaLaborable(3, "08:00"), ClienteTiie.Json);

        Fabrica.Fallas.Provocadas.ShouldBe(1);
        respuesta.StatusCode.ShouldBe(HttpStatusCode.OK);
        var filas = await ConDbAsync(db => db.Plantillas.AsNoTracking().Where(p => p.OfertaId == oferta.OfertaId).ToListAsync());
        filas.Count.ShouldBe(5);
        filas.ShouldAllBe(p => p.Hora == new TimeOnly(8, 0) && p.Turnos == 3);
    }

    private static Task<HttpResponseMessage> AjustarAsync(ClienteTiie cliente, CupoAdmin cupo, object cambios) =>
        cliente.Http.PatchAsJsonAsync($"/api/admin/cupos/{cupo.CupoId}", cambios, ClienteTiie.Json);

    private static Task<HttpResponseMessage> RestablecerAsync(ClienteTiie cliente, int cupoId, string? version) =>
        cliente.PostAsync($"/api/admin/cupos/{cupoId}/restablecimiento", new { version });

    [Fact]
    public async Task RN07_el_panel_muestra_por_que_esta_cerrado_cada_cupo_y_si_su_capacidad_es_manual()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        var miercoles = Jueves.AddDays(-1);
        var conCita = await ConDbAsync(db => db.Cupos.Where(c => c.Fecha == miercoles && c.Hora == new TimeOnly(10, 0)).Select(c => c.CupoId).SingleAsync());
        await ConDbAsync(db => db.Cupos.Where(c => c.CupoId == conCita).ExecuteUpdateAsync(s => s.SetProperty(c => c.Ocupados, (short)1)));
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        var jueves = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0));
        (await AjustarAsync(supervisor, jueves, new { capacidad = (short)5, cerrado = true, version = jueves.Version })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await supervisor.PostAsync("/api/admin/bloqueos", new { desde = "2026-11-06", hasta = "2026-11-06", moduloId = oferta.ModuloId, motivo = "Obra" }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        (await supervisor.Http.PutAsJsonAsync($"/api/admin/ofertas/{oferta.OfertaId}/plantilla", PlantillaLaborable(2, "09:00"), ClienteTiie.Json))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        var cupos = (await supervisor.Http.GetFromJsonAsync<List<CupoAdmin>>($"/api/admin/ofertas/{oferta.OfertaId}/cupos", ClienteTiie.Json))!;

        var aMano = cupos.Single(c => c.Fecha == Jueves && c.Hora == new TimeOnly(9, 0));
        (aMano.MotivoCierre, aMano.CapacidadManual).ShouldBe((MotivoCierre.Personal, true));
        cupos.Single(c => c.Fecha == Jueves.AddDays(1) && c.Hora == new TimeOnly(9, 0)).MotivoCierre.ShouldBe(MotivoCierre.Bloqueo);
        cupos.Single(c => c.CupoId == conCita).MotivoCierre.ShouldBe(MotivoCierre.FueraDePlantilla);
        cupos.Where(c => !c.Cerrado).ShouldAllBe(c => c.MotivoCierre == null && !c.CapacidadManual);
    }

    [Fact]
    public async Task RN04_volver_a_la_plantilla_devuelve_la_capacidad_y_reabre_un_cupo_cerrado_a_mano()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        var cupo = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0));
        var ajustado = await (await AjustarAsync(supervisor, cupo, new { capacidad = (short)5, cerrado = true, version = cupo.Version })).LeerAsync<CupoAdmin>();

        var respuesta = await RestablecerAsync(supervisor, cupo.CupoId, ajustado.Version);

        respuesta.StatusCode.ShouldBe(HttpStatusCode.OK);
        var restablecido = await respuesta.LeerAsync<CupoAdmin>();
        (restablecido.Capacidad, restablecido.Cerrado, restablecido.MotivoCierre, restablecido.CapacidadManual).ShouldBe(((short)2, false, (MotivoCierre?)null, false));
        (await ConDbAsync(db => db.Auditorias.CountAsync(a => a.Accion == "Cupo.Restablecer"))).ShouldBe(1);
    }

    [Fact]
    public async Task RN07_volver_a_la_plantilla_deja_cerrado_el_cupo_que_cubre_un_bloqueo_y_quitarlo_lo_reabre()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        var cupo = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0));
        (await AjustarAsync(supervisor, cupo, new { cerrado = true, version = cupo.Version })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var bloqueo = await (await supervisor.PostAsync("/api/admin/bloqueos",
            new { desde = "2026-11-05", hasta = "2026-11-05", moduloId = oferta.ModuloId, motivo = "Obra" })).LeerAsync<BloqueoCreado>();

        var restablecido = await (await RestablecerAsync(supervisor, cupo.CupoId, (await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0))).Version))
            .LeerAsync<CupoAdmin>();
        (await supervisor.Http.DeleteAsync(new Uri($"/api/admin/bloqueos/{bloqueo.BloqueoId}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (restablecido.Cerrado, restablecido.MotivoCierre).ShouldBe((true, (MotivoCierre?)MotivoCierre.Bloqueo));
        (await LeerCupoAsync(cupo.CupoId)).Cerrado.ShouldBeFalse();
    }

    [Fact]
    public async Task RN04_volver_a_la_plantilla_deja_cerrado_el_cupo_cuya_hora_ya_no_esta_en_la_plantilla()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        var cupo = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(10, 0));
        (await AjustarAsync(supervisor, cupo, new { cerrado = true, version = cupo.Version })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await supervisor.Http.PutAsJsonAsync($"/api/admin/ofertas/{oferta.OfertaId}/plantilla", PlantillaLaborable(2, "09:00"), ClienteTiie.Json))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        var restablecido = await (await RestablecerAsync(supervisor, cupo.CupoId, (await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(10, 0))).Version))
            .LeerAsync<CupoAdmin>();

        (restablecido.Cerrado, restablecido.MotivoCierre).ShouldBe((true, (MotivoCierre?)MotivoCierre.FueraDePlantilla));
    }

    [Fact]
    public async Task RN04_un_cupo_fuera_de_la_plantilla_que_el_personal_reabre_no_lo_borra_el_generador_y_volver_a_la_plantilla_lo_cierra()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        var cupo = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(10, 0));
        (await AjustarAsync(supervisor, cupo, new { cerrado = true, version = cupo.Version })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await supervisor.Http.PutAsJsonAsync($"/api/admin/ofertas/{oferta.OfertaId}/plantilla", PlantillaLaborable(2, "09:00"), ClienteTiie.Json))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        // Las 10:00 ya no están en la plantilla, pero el supervisor la abre como hora extra.
        var fuera = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(10, 0));
        var abierto = await (await AjustarAsync(supervisor, fuera, new { cerrado = false, version = fuera.Version })).LeerAsync<CupoAdmin>();
        await GenerarCuposAsync(oferta.OfertaId);                            // la generación nocturna no la borra
        var trasGenerar = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(10, 0));
        var restablecido = await (await RestablecerAsync(supervisor, cupo.CupoId, trasGenerar.Version)).LeerAsync<CupoAdmin>();

        (abierto.Cerrado, abierto.AperturaManual).ShouldBe((false, true));
        (trasGenerar.Cerrado, trasGenerar.AperturaManual).ShouldBe((false, true));
        (restablecido.Cerrado, restablecido.MotivoCierre, restablecido.AperturaManual).ShouldBe((true, (MotivoCierre?)MotivoCierre.FueraDePlantilla, false));
    }

    [Fact]
    public async Task RN07_un_cupo_que_el_personal_abre_bajo_un_bloqueo_queda_abierto_a_mano_y_volver_a_la_plantilla_lo_cierra()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        (await supervisor.PostAsync("/api/admin/bloqueos", new { desde = "2026-11-05", hasta = "2026-11-05", moduloId = oferta.ModuloId, motivo = "Obra" }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        var cupo = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0));

        var abierto = await (await AjustarAsync(supervisor, cupo, new { cerrado = false, version = cupo.Version })).LeerAsync<CupoAdmin>();
        var restablecido = await (await RestablecerAsync(supervisor, cupo.CupoId, abierto.Version)).LeerAsync<CupoAdmin>();

        (abierto.Cerrado, abierto.MotivoCierre, abierto.AperturaManual).ShouldBe((false, (MotivoCierre?)null, true));
        (restablecido.Cerrado, restablecido.MotivoCierre, restablecido.AperturaManual).ShouldBe((true, (MotivoCierre?)MotivoCierre.Bloqueo, false));
    }

    [Fact]
    public async Task RN07_un_bloqueo_nuevo_cierra_el_cupo_que_el_personal_habia_abierto()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        (await supervisor.PostAsync("/api/admin/bloqueos", new { desde = "2026-11-05", hasta = "2026-11-05", moduloId = oferta.ModuloId, motivo = "Obra" }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        var cupo = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0));
        (await AjustarAsync(supervisor, cupo, new { cerrado = false, version = cupo.Version })).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await supervisor.PostAsync("/api/admin/bloqueos", new { desde = "2026-11-05", hasta = "2026-11-05", ofertaId = oferta.OfertaId, motivo = "Sin sistema" }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        var cerrado = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0));
        (cerrado.Cerrado, cerrado.MotivoCierre, cerrado.AperturaManual).ShouldBe((true, (MotivoCierre?)MotivoCierre.Bloqueo, false));
    }

    [Fact]
    public async Task RN04_reabrir_un_cupo_que_solo_cerro_el_personal_no_lo_marca_abierto_a_mano()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        var cupo = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0));
        var cerrado = await (await AjustarAsync(supervisor, cupo, new { cerrado = true, version = cupo.Version })).LeerAsync<CupoAdmin>();

        var reabierto = await (await AjustarAsync(supervisor, cerrado, new { cerrado = false, version = cerrado.Version })).LeerAsync<CupoAdmin>();

        (reabierto.Cerrado, reabierto.MotivoCierre, reabierto.AperturaManual).ShouldBe((false, (MotivoCierre?)null, false));
    }

    [Fact]
    public async Task RN02_volver_a_la_plantilla_no_deja_la_capacidad_por_debajo_de_los_lugares_ocupados()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        var cupo = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0));
        (await AjustarAsync(supervisor, cupo, new { capacidad = (short)5, version = cupo.Version })).StatusCode.ShouldBe(HttpStatusCode.OK);
        await ConDbAsync(db => db.Cupos.Where(c => c.CupoId == cupo.CupoId).ExecuteUpdateAsync(s => s.SetProperty(c => c.Ocupados, (short)3)));

        var restablecido = await (await RestablecerAsync(supervisor, cupo.CupoId, (await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0))).Version))
            .LeerAsync<CupoAdmin>();

        (restablecido.Capacidad, restablecido.Ocupados, restablecido.CapacidadManual).ShouldBe(((short)3, (short)3, false));
    }

    [Fact]
    public async Task Volver_a_la_plantilla_no_cambia_un_cupo_de_un_dia_pasado_pero_si_uno_de_hoy()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        var miercoles = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves.AddDays(-1), new TimeOnly(9, 0));
        var jueves = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0));
        (await AjustarAsync(supervisor, miercoles, new { capacidad = (short)5, version = miercoles.Version })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AjustarAsync(supervisor, jueves, new { capacidad = (short)5, version = jueves.Version })).StatusCode.ShouldBe(HttpStatusCode.OK);
        // El miércoles ya pasó: su capacidad cuenta en el reporte de ocupación y no debe cambiar.
        FijarReloj(Jueves, new TimeOnly(8, 0));
        using var supervisorDelJueves = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);

        var pasado = await RestablecerAsync(supervisorDelJueves, miercoles.CupoId, await LeerVersionAsync(miercoles.CupoId));
        var deHoy = await RestablecerAsync(supervisorDelJueves, jueves.CupoId, await LeerVersionAsync(jueves.CupoId));

        pasado.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await pasado.ProblemaAsync()).GetProperty("errors").GetProperty("fecha")[0].GetString()
            .ShouldBe("Un cupo de un día pasado ya no se puede devolver a la plantilla.");
        (await LeerCupoAsync(miercoles.CupoId)).Capacidad.ShouldBe((short)5);
        deHoy.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await LeerCupoAsync(jueves.CupoId)).Capacidad.ShouldBe((short)2);
    }

    private Task<string> LeerVersionAsync(int cupoId) =>
        ConDbAsync(db => db.Cupos.Where(c => c.CupoId == cupoId).Select(c => Convert.ToBase64String(c.RowVersion)).SingleAsync());

    [Fact]
    public async Task Volver_a_la_plantilla_exige_la_version_vigente_y_solo_lo_hace_el_supervisor_del_modulo()
    {
        FijarReloj(Hoy, new TimeOnly(18, 0));
        var oferta = await OfertaAsync(diasVentana: 7);
        await GenerarCuposAsync(oferta.OfertaId);
        using var supervisor = await ClienteComoAsync(Roles.Supervisor, oferta.ModuloId);
        using var capturista = await ClienteComoAsync(Roles.Capturista, oferta.ModuloId);
        using var supervisorAjeno = await ClienteComoAsync(Roles.Supervisor, await ModuloAsync("Módulo ajeno"));
        var cupo = await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0));
        (await AjustarAsync(supervisor, cupo, new { capacidad = (short)5, version = cupo.Version })).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await (await RestablecerAsync(supervisor, cupo.CupoId, null)).CodigoAsync()).ShouldBe(nameof(CodigoError.Validacion));
        (await (await RestablecerAsync(supervisor, cupo.CupoId, cupo.Version)).CodigoAsync()).ShouldBe(nameof(CodigoError.Conflicto));
        var vigente = (await CupoDelPanelAsync(supervisor, oferta.OfertaId, Jueves, new TimeOnly(9, 0))).Version;
        (await RestablecerAsync(capturista, cupo.CupoId, vigente)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        // Un cupo de otro módulo responde 404 para no revelar que existe.
        (await RestablecerAsync(supervisorAjeno, cupo.CupoId, vigente)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await LeerCupoAsync(cupo.CupoId)).Capacidad.ShouldBe((short)5);
    }

    [Fact]
    public async Task El_personal_solo_ve_bloqueos_generales_y_de_sus_modulos()
    {
        var propio = await OfertaAsync();
        var ajeno = await OfertaAsync();
        using var admin = await ClienteComoAsync(Roles.Administrador);
        await admin.PostAsync("/api/admin/bloqueos", new { desde = "2026-12-01", hasta = "2026-12-01", motivo = "General" });
        await admin.PostAsync("/api/admin/bloqueos", new { desde = "2026-12-02", hasta = "2026-12-02", moduloId = propio.ModuloId, motivo = "Propio" });
        await admin.PostAsync("/api/admin/bloqueos", new { desde = "2026-12-03", hasta = "2026-12-03", ofertaId = ajeno.OfertaId, motivo = "Ajeno" });
        using var capturista = await ClienteComoAsync(Roles.Capturista, propio.ModuloId);

        var lista = await capturista.Http.GetFromJsonAsync<List<BloqueoResumen>>("/api/admin/bloqueos", ClienteTiie.Json);

        lista!.Select(b => b.Motivo).Order().ShouldBe(["General", "Propio"]);
    }
}
