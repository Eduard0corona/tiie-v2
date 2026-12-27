using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Tiie.Aplicacion.Bitacora;
using Tiie.Aplicacion.Catalogos;
using Tiie.Aplicacion.Comun;
using Tiie.Aplicacion.Puertos;
using Tiie.Dominio.Agenda;
using Tiie.Dominio.Errores;

namespace Tiie.Aplicacion.Horarios;

public sealed record HoraPlantilla(TimeOnly Hora, byte Turnos);

/// <summary>Un día de la semana: 0 = domingo … 6 = sábado.</summary>
public sealed record DiaPlantilla(byte DiaSemana, IReadOnlyList<HoraPlantilla> Horas);

public sealed record PlantillaSemanal(IReadOnlyList<DiaPlantilla> Dias);

/// <summary>Plantilla semanal de una oferta (RF-14, RN-04 a RN-06). Guardarla regenera los cupos futuros.</summary>
public sealed class PlantillasManejador(
    ITiieDb db, IAutorizacionModulo alcance, GeneradorCupos generador, RegistroAuditoria auditoria)
{
    public async Task<PlantillaSemanal> ObtenerAsync(int ofertaId, CancellationToken ct)
    {
        alcance.ExigirAcceso(await OfertasManejador.ModuloDeAsync(db, ofertaId, ct));
        var filas = await db.Plantillas.AsNoTracking()
            .Where(p => p.OfertaId == ofertaId)
            .Select(p => new { p.DiaSemana, p.Hora, p.Turnos })
            .ToListAsync(ct);
        return new PlantillaSemanal([.. filas
            .GroupBy(f => f.DiaSemana)
            .OrderBy(g => g.Key)
            .Select(g => new DiaPlantilla((byte)g.Key, [.. g.OrderBy(f => f.Hora).Select(f => new HoraPlantilla(f.Hora, f.Turnos))]))]);
    }

    /// <summary>Reemplaza la semana completa y regenera los cupos de mañana al final de la ventana.</summary>
    public async Task<ResumenGeneracion> GuardarAsync(int ofertaId, PlantillaSemanal plantilla, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plantilla);
        alcance.ExigirAcceso(await OfertasManejador.ModuloDeAsync(db, ofertaId, ct));
        Validar(plantilla);

        var horas = plantilla.Dias
            .SelectMany(d => d.Horas.Select(h => (Dia: (DayOfWeek)d.DiaSemana, Hora: new TimeOnly(h.Hora.Hour, h.Hora.Minute), h.Turnos)))
            .ToList();

        // Las filas nacen dentro de la operación: en un reintento, unas creadas afuera llegarían con las llaves del intento fallido.
        await db.EnTransaccionAsync(async ct2 =>
        {
            await db.Plantillas.Where(p => p.OfertaId == ofertaId).ExecuteDeleteAsync(ct2);
            db.Plantillas.AddRange(horas.Select(h => new PlantillaHorario { OfertaId = ofertaId, DiaSemana = h.Dia, Hora = h.Hora, Turnos = h.Turnos }));
            await db.SaveChangesAsync(ct2);
            return true;
        }, ct);

        var resumen = await generador.GenerarAsync(ofertaId, ct);
        await auditoria.RegistrarAsync("Plantilla.Guardar", "Oferta", ofertaId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            new { horas = horas.Count, turnos = horas.Sum(h => h.Turnos), resumen }, null, ct);
        return resumen;
    }

    private static void Validar(PlantillaSemanal plantilla)
    {
        if (plantilla.Dias.Any(d => d.DiaSemana > 6))
            throw Validaciones.Error("dias", "El día de la semana va de 0 (domingo) a 6 (sábado).");
        if (plantilla.Dias.GroupBy(d => d.DiaSemana).Any(g => g.Count() > 1))
            throw Validaciones.Error("dias", "Cada día de la semana aparece una sola vez.");
        foreach (var dia in plantilla.Dias)
        {
            if (dia.Horas.Any(h => h.Turnos == 0))
                throw Validaciones.Error("dias", "Cada hora necesita al menos un turno.");
            if (dia.Horas.GroupBy(h => new TimeOnly(h.Hora.Hour, h.Hora.Minute)).Any(g => g.Count() > 1))
                throw Validaciones.Error("dias", "Una hora aparece dos veces en el mismo día.");
        }
    }
}

/// <summary>Por qué está cerrado un cupo, para que el personal sepa qué lo reabre.</summary>
public enum MotivoCierre
{
    /// <summary>Lo cierra un bloqueo; se reabre al quitarlo.</summary>
    Bloqueo,
    /// <summary>Lo cerró el personal; solo el personal lo reabre o lo devuelve a la plantilla.</summary>
    Personal,
    /// <summary>Su hora salió de la plantilla; se reabre si la hora vuelve.</summary>
    FueraDePlantilla,
}

/// <param name="MotivoCierre">Vacío si el cupo está abierto.</param>
/// <param name="CapacidadManual">El personal fijó la capacidad y la plantilla ya no la cambia.</param>
/// <param name="AperturaManual">El personal lo abrió aunque un bloqueo o la plantilla lo cerraban.</param>
public sealed record CupoAdmin(
    int CupoId, DateOnly Fecha, TimeOnly Hora, short Capacidad, short Ocupados, bool Cerrado, MotivoCierre? MotivoCierre,
    bool CapacidadManual, bool AperturaManual, string Version);

public sealed record AjusteCupo(short? Capacidad, bool? Cerrado, string? Version);

public sealed record RestablecerCupo(string? Version);

/// <summary>Consulta y ajuste de cupos por el personal (RF-15).</summary>
public sealed class CuposManejador(
    ITiieDb db, IAutorizacionModulo alcance, Reloj.RelojAgenda reloj, RegistroAuditoria auditoria)
{
    /// <summary>Un cierre del personal manda sobre el de la plantilla, y este sobre el de un bloqueo.</summary>
    private static readonly Expression<Func<Cupo, CupoAdmin>> AAdmin = c => new CupoAdmin(
        c.CupoId, c.Fecha, c.Hora, c.Capacidad, c.Ocupados, c.Cerrado,
        !c.Cerrado ? null
            : c.CierreManual ? MotivoCierre.Personal
            : c.FueraDePlantilla ? MotivoCierre.FueraDePlantilla
            : MotivoCierre.Bloqueo,
        c.CapacidadManual,
        c.AperturaManual,
        Versiones.ATexto(c.RowVersion));

    /// <summary>Cupos de una oferta; por omisión de hoy al final de la ventana (el personal también ve hoy).</summary>
    public async Task<IReadOnlyList<CupoAdmin>> ListarAsync(int ofertaId, DateOnly? desde, DateOnly? hasta, CancellationToken ct)
    {
        alcance.ExigirAcceso(await OfertasManejador.ModuloDeAsync(db, ofertaId, ct));
        var hoy = reloj.HoyLocal();
        var dias = await db.Ofertas.Where(o => o.OfertaId == ofertaId).Select(o => o.DiasVentana).SingleAsync(ct);
        var inicio = desde ?? hoy;
        var fin = hasta ?? hoy.AddDays(dias);
        if (fin.DayNumber - inicio.DayNumber > 366)
            throw Validaciones.Error("hasta", "El rango no puede pasar de un año.");

        return await db.Cupos.AsNoTracking()
            .Where(c => c.OfertaId == ofertaId && c.Fecha >= inicio && c.Fecha <= fin)
            .OrderBy(c => c.Fecha).ThenBy(c => c.Hora)
            .Select(AAdmin)
            .ToListAsync(ct);
    }

    /// <summary>
    /// Cambia capacidad o cierre con un UPDATE condicional: la capacidad nunca queda por debajo de los lugares
    /// ocupados, aunque entre una reserva en ese instante (RN-02). Lo que el personal cambia aquí queda fijo: quitar
    /// un bloqueo no reabre su cierre, el generador no revierte su capacidad ni borra o cierra lo que abrió
    /// (docs/03#generación-de-cupos).
    /// </summary>
    public async Task<CupoAdmin> AjustarAsync(int cupoId, AjusteCupo ajuste, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ajuste);
        var cupo = await db.Cupos.AsNoTracking()
            .Where(c => c.CupoId == cupoId)
            .Select(c => new { c.Oferta.ModuloId, c.Fecha, c.Capacidad, c.Cerrado, c.CierreManual, c.CapacidadManual })
            .SingleOrDefaultAsync(ct) ?? throw new NoEncontradoException();
        alcance.ExigirAcceso(cupo.ModuloId);
        var version = Versiones.DeTexto(ajuste.Version);
        // La capacidad de un día pasado cuenta en el reporte de ocupación; hoy sí se ajusta desde el mostrador.
        if (cupo.Fecha < reloj.HoyLocal())
            throw Validaciones.Error("fecha", "Un cupo de un día pasado ya no se puede ajustar.");
        if (ajuste.Capacidad is <= 0)
            throw Validaciones.Error("capacidad", "La capacidad debe ser mayor que cero.");

        var capacidad = ajuste.Capacidad ?? cupo.Capacidad;
        var cerrado = ajuste.Cerrado ?? cupo.Cerrado;
        // Solo un cambio real cuenta como decisión del personal; la versión garantiza que «cupo» sigue vigente.
        var cierreManual = cerrado == cupo.Cerrado ? cupo.CierreManual : cerrado;
        var capacidadManual = cupo.CapacidadManual || capacidad != cupo.Capacidad;
        // Abrir cuenta como apertura manual solo si la plantilla o un bloqueo lo tendrían cerrado; reabrir lo que
        // cerró el mismo personal lo devuelve a como estaba. Cerrar quita la apertura.
        var abre = cupo.Cerrado && !cerrado;
        var cambiaCierre = cerrado != cupo.Cerrado;
        var filas = await db.Cupos
            .Where(c => c.CupoId == cupoId && c.RowVersion == version && c.Ocupados <= capacidad)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Capacidad, capacidad)
                .SetProperty(c => c.Cerrado, cerrado)
                .SetProperty(c => c.CierreManual, cierreManual)
                .SetProperty(c => c.AperturaManual, c => abre
                    ? c.FueraDePlantilla || db.Bloqueos.Any(b => b.Desde <= c.Fecha && b.Hasta >= c.Fecha
                        && ((b.ModuloId == null && b.OfertaId == null) || b.ModuloId == cupo.ModuloId || b.OfertaId == c.OfertaId))
                    : !cambiaCierre && c.AperturaManual)
                .SetProperty(c => c.CapacidadManual, capacidadManual), ct);
        if (filas == 0)
        {
            var actual = await db.Cupos.AsNoTracking().Where(c => c.CupoId == cupoId).Select(c => new { c.RowVersion, c.Ocupados }).SingleAsync(ct);
            if (!actual.RowVersion.SequenceEqual(version))
                throw new Dominio.Errores.ReglaNegocioException(Dominio.Errores.CodigoError.Conflicto);
            throw Validaciones.Error("capacidad", $"La capacidad no puede ser menor que los {actual.Ocupados} lugares ocupados.");
        }

        await auditoria.RegistrarAsync("Cupo.Ajustar", "Cupo", cupoId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            new { capacidad = new { anterior = cupo.Capacidad, nuevo = capacidad }, cerrado = new { anterior = cupo.Cerrado, nuevo = cerrado } }, null, ct);
        return await LeerAsync(cupoId, ct);
    }

    /// <summary>
    /// Quita los ajustes del personal y deja el cupo como lo dejaría la plantilla: la capacidad vuelve a los turnos de
    /// su hora (nunca por debajo de los ocupados, RN-02) y queda cerrado solo si un bloqueo cubre la fecha (RN-07) o
    /// la hora ya no está en la plantilla, lo haya cerrado o abierto el personal. Con la versión vigente, igual que el
    /// ajuste. Solo de hoy en adelante: la capacidad de un día pasado cuenta en el reporte de ocupación y la plantilla
    /// tampoco la cambia.
    /// </summary>
    public async Task<CupoAdmin> RestablecerAsync(int cupoId, RestablecerCupo solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var cupo = await db.Cupos.AsNoTracking()
            .Where(c => c.CupoId == cupoId)
            .Select(c => new { c.OfertaId, c.Oferta.ModuloId, c.Fecha, c.Hora, c.Capacidad, c.Cerrado })
            .SingleOrDefaultAsync(ct) ?? throw new NoEncontradoException();
        alcance.ExigirAcceso(cupo.ModuloId);
        var version = Versiones.DeTexto(solicitud.Version);
        if (cupo.Fecha < reloj.HoyLocal())
            throw Validaciones.Error("fecha", "Un cupo de un día pasado ya no se puede devolver a la plantilla.");

        var dia = cupo.Fecha.DayOfWeek;
        var turnos = await db.Plantillas.AsNoTracking()
            .Where(p => p.OfertaId == cupo.OfertaId && p.DiaSemana == dia && p.Hora == cupo.Hora)
            .Select(p => (short?)p.Turnos)
            .SingleOrDefaultAsync(ct);
        // Fuera de la plantilla no hay turnos a los cuales volver: la capacidad se queda como está.
        var capacidadPlantilla = turnos ?? (short)-1;

        // El bloqueo se consulta en la misma sentencia: borrar un bloqueo no cambia la versión de un cupo cerrado a mano,
        // así que una lectura previa podría dejarlo cerrado «por bloqueo» sin que ninguno lo cubra.
        var filas = await db.Cupos
            .Where(c => c.CupoId == cupoId && c.RowVersion == version)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Capacidad, c => !c.CapacidadManual || capacidadPlantilla < 0 ? c.Capacidad
                    : c.Ocupados > capacidadPlantilla ? c.Ocupados : capacidadPlantilla)
                .SetProperty(c => c.Cerrado, c => c.FueraDePlantilla || db.Bloqueos.Any(b => b.Desde <= c.Fecha && b.Hasta >= c.Fecha
                    && ((b.ModuloId == null && b.OfertaId == null) || b.ModuloId == cupo.ModuloId || b.OfertaId == c.OfertaId)))
                .SetProperty(c => c.CierreManual, false)
                .SetProperty(c => c.AperturaManual, false)
                .SetProperty(c => c.CapacidadManual, false), ct);
        if (filas == 0)
            throw new Dominio.Errores.ReglaNegocioException(Dominio.Errores.CodigoError.Conflicto);

        var restablecido = await LeerAsync(cupoId, ct);
        await auditoria.RegistrarAsync("Cupo.Restablecer", "Cupo", cupoId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            new
            {
                capacidad = new { anterior = cupo.Capacidad, nuevo = restablecido.Capacidad },
                cerrado = new { anterior = cupo.Cerrado, nuevo = restablecido.Cerrado },
            }, null, ct);
        return restablecido;
    }

    private Task<CupoAdmin> LeerAsync(int cupoId, CancellationToken ct) =>
        db.Cupos.AsNoTracking().Where(c => c.CupoId == cupoId).Select(AAdmin).SingleAsync(ct);
}
