using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tiie.Aplicacion.Puertos;
using Tiie.Aplicacion.Reloj;
using Tiie.Dominio.Agenda;

namespace Tiie.Aplicacion.Horarios;

/// <summary>Resumen de una generación de cupos, que el panel muestra al guardar una plantilla (RF-14).</summary>
public sealed record ResumenGeneracion(int CuposCreados, int CuposActualizados, int CuposEliminados, int CuposConCitasSinCambio)
{
    public static ResumenGeneracion Vacio { get; } = new(0, 0, 0, 0);

    public ResumenGeneracion Mas(ResumenGeneracion otro)
    {
        ArgumentNullException.ThrowIfNull(otro);
        return new(CuposCreados + otro.CuposCreados, CuposActualizados + otro.CuposActualizados,
            CuposEliminados + otro.CuposEliminados, CuposConCitasSinCambio + otro.CuposConCitasSinCambio);
    }
}

/// <summary>
/// Crea y ajusta los cupos de mañana a hoy + ventana a partir de la plantilla (docs/03#generación-de-cupos).
/// Es idempotente y nunca modifica cupos de hoy ni de fechas pasadas. Los cambios de capacidad son UPDATE
/// condicionales, así que conviven con reservas simultáneas.
/// </summary>
public sealed class GeneradorCupos(ITiieDb db, RelojAgenda reloj, ILogger<GeneradorCupos> logger)
{
    /// <summary>
    /// Todas las ofertas activas con módulo y tipo de trámite activos. Una oferta que falla no detiene a las demás:
    /// se registra y, al final, <see cref="GeneracionIncompletaException"/> deja el proceso con resultado de error.
    /// </summary>
    public async Task<ResumenGeneracion> GenerarTodasAsync(CancellationToken ct)
    {
        var ofertas = await db.Ofertas.AsNoTracking()
            .Where(o => o.Activo && o.Modulo.Activo && o.TipoTramite.Activo)
            .OrderBy(o => o.OfertaId)
            .Select(o => o.OfertaId)
            .ToListAsync(ct);
        var total = ResumenGeneracion.Vacio;
        var fallidas = new List<int>();
        foreach (var ofertaId in ofertas)
        {
            try
            {
                total = total.Mas(await GenerarAsync(ofertaId, ct));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Los cupos nuevos que no se guardaron siguen en el contexto: sin limpiar, la siguiente oferta los reintentaría.
                db.ChangeTracker.Clear();
                fallidas.Add(ofertaId);
                logger.LogError(ex, "No se generaron los cupos de la oferta {OfertaId}", ofertaId);
            }
        }
        if (fallidas.Count > 0)
            throw new GeneracionIncompletaException(fallidas, total);
        return total;
    }

    /// <summary>
    /// Las ofertas activas que cumplen <paramref name="cuales"/>, por ejemplo las de un módulo o un tipo de trámite que se
    /// acaba de activar: sin esto, sus cupos esperarían al proceso diario. Un error se propaga, como al guardar una oferta.
    /// </summary>
    public async Task<ResumenGeneracion> GenerarOfertasAsync(Expression<Func<Oferta, bool>> cuales, CancellationToken ct)
    {
        var ofertas = await db.Ofertas.AsNoTracking()
            .Where(cuales)
            .Where(o => o.Activo && o.Modulo.Activo && o.TipoTramite.Activo)
            .OrderBy(o => o.OfertaId)
            .Select(o => o.OfertaId)
            .ToListAsync(ct);
        var total = ResumenGeneracion.Vacio;
        foreach (var ofertaId in ofertas)
            total = total.Mas(await GenerarAsync(ofertaId, ct));
        return total;
    }

    public async Task<ResumenGeneracion> GenerarAsync(int ofertaId, CancellationToken ct)
    {
        var oferta = await db.Ofertas.AsNoTracking()
            .Where(o => o.OfertaId == ofertaId)
            .Select(o => new { o.OfertaId, o.ModuloId, o.DiasVentana, Activa = o.Activo && o.Modulo.Activo && o.TipoTramite.Activo })
            .SingleOrDefaultAsync(ct);
        if (oferta is not { Activa: true })
            return ResumenGeneracion.Vacio;

        var hoy = reloj.HoyLocal();
        var desde = hoy.AddDays(1);
        var hasta = hoy.AddDays(oferta.DiasVentana);

        var plantilla = (await db.Plantillas.AsNoTracking()
                .Where(p => p.OfertaId == ofertaId)
                .Select(p => new { p.DiaSemana, p.Hora, p.Turnos })
                .ToListAsync(ct))
            .ToLookup(p => p.DiaSemana);
        var existentes = (await db.Cupos.AsNoTracking()
                .Where(c => c.OfertaId == ofertaId && c.Fecha >= desde && c.Fecha <= hasta)
                .Select(c => new { c.CupoId, c.Fecha, c.Hora, c.Capacidad, c.Ocupados, c.CierreManual, c.FueraDePlantilla, c.CapacidadManual })
                .ToListAsync(ct))
            .ToDictionary(c => (c.Fecha, c.Hora));
        var bloqueos = await db.Bloqueos.AsNoTracking()
            .Where(b => b.Desde <= hasta && b.Hasta >= desde)
            .Where(b => (b.ModuloId == null && b.OfertaId == null) || b.ModuloId == oferta.ModuloId || b.OfertaId == ofertaId)
            .Select(b => new { b.Desde, b.Hasta })
            .ToListAsync(ct);

        var nuevos = new List<Cupo>();
        var ajustes = new Dictionary<short, List<int>>();        // turnos de la plantilla → cupos a ajustar
        var sinHora = new List<int>();                            // cupos cuya hora ya no está en la plantilla
        var deVuelta = new Dictionary<bool, List<int>>              // la hora volvió: ¿lo cubre un bloqueo? → cupos
        {
            [false] = [],
            [true] = [],
        };
        var conCitasSinCambio = 0;

        for (var fecha = desde; fecha <= hasta; fecha = fecha.AddDays(1))
        {
            var horas = plantilla[fecha.DayOfWeek].ToDictionary(p => p.Hora, p => (short)p.Turnos);
            foreach (var (hora, turnos) in horas)
            {
                var bloqueado = bloqueos.Any(b => b.Desde <= fecha && b.Hasta >= fecha);   // RN-07
                if (!existentes.TryGetValue((fecha, hora), out var cupo))
                {
                    nuevos.Add(new Cupo { OfertaId = ofertaId, Fecha = fecha, Hora = hora, Capacidad = turnos, Cerrado = bloqueado });
                    continue;
                }
                if (cupo.FueraDePlantilla)
                    deVuelta[bloqueado].Add(cupo.CupoId);
                // La capacidad que fijó el personal manda sobre la plantilla (H-3.6).
                if (cupo.CapacidadManual)
                    continue;
                // Con citas, la capacidad nunca baja de los lugares ocupados.
                var capacidadDeseada = Math.Max(turnos, cupo.Ocupados);
                if (cupo.Ocupados > turnos)
                    conCitasSinCambio++;
                if (cupo.Capacidad != capacidadDeseada)
                {
                    if (!ajustes.TryGetValue(turnos, out var lista))
                        ajustes[turnos] = lista = [];
                    lista.Add(cupo.CupoId);
                }
            }
            sinHora.AddRange(existentes.Values
                .Where(c => c.Fecha == fecha && !horas.ContainsKey(c.Hora))
                .Select(c => c.CupoId));
        }

        var actualizados = 0;
        foreach (var (turnos, ids) in ajustes)
        {
            actualizados += await db.Cupos
                .Where(c => ids.Contains(c.CupoId))
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Capacidad, c => c.Ocupados > turnos ? c.Ocupados : turnos), ct);
        }

        // Si la hora volvió a la plantilla, el cupo queda como si fuera nuevo: abierto, salvo bloqueo o cierre del personal.
        // Una apertura del personal sigue mandando sobre el bloqueo; sin bloqueo ya no hace falta.
        foreach (var (bloqueado, ids) in deVuelta.Where(d => d.Value.Count > 0))
        {
            actualizados += await db.Cupos
                .Where(c => ids.Contains(c.CupoId))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.FueraDePlantilla, false)
                    .SetProperty(c => c.Cerrado, c => c.CierreManual || (bloqueado && !c.AperturaManual))
                    .SetProperty(c => c.AperturaManual, c => bloqueado && c.AperturaManual), ct);
        }

        var eliminados = 0;
        if (sinHora.Count > 0)
        {
            // Solo se borra un cupo que nunca tuvo citas (una cancelada o reprogramada sigue apuntando a él) ni ajustes
            // del personal, que se conservan por si la hora vuelve.
            eliminados = await db.Cupos
                .Where(c => sinHora.Contains(c.CupoId) && c.Ocupados == 0 && !c.CierreManual && !c.CapacidadManual && !c.AperturaManual)
                .Where(c => !db.Citas.Any(x => x.CupoId == c.CupoId))
                .ExecuteDeleteAsync(ct);
            // Los demás se cierran para que no acepten más reservas, salvo los que abrió el personal: esos siguen
            // abiertos y quedan marcados fuera de la plantilla para «Volver a la plantilla». En el resumen cuentan
            // solo los que se cierran con citas vigentes.
            conCitasSinCambio += await db.Cupos
                .Where(c => sinHora.Contains(c.CupoId) && !c.FueraDePlantilla && c.Ocupados > 0 && !c.Cerrado && !c.AperturaManual)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Cerrado, true).SetProperty(c => c.FueraDePlantilla, true), ct);
            await db.Cupos
                .Where(c => sinHora.Contains(c.CupoId) && !c.FueraDePlantilla)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Cerrado, c => !c.AperturaManual).SetProperty(c => c.FueraDePlantilla, true), ct);
        }

        if (nuevos.Count > 0)
        {
            db.Cupos.AddRange(nuevos);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }

        return new ResumenGeneracion(nuevos.Count, actualizados, eliminados, conCitasSinCambio);
    }
}

/// <summary>
/// La generación de algunas ofertas falló; las demás sí se generaron. El proceso diario queda con resultado de error
/// para que se revise el log, sin detener la ventana de las ofertas sanas.
/// </summary>
public sealed class GeneracionIncompletaException : Exception
{
    public GeneracionIncompletaException()
        : this([], ResumenGeneracion.Vacio) { }

    public GeneracionIncompletaException(string message)
        : base(message) { }

    public GeneracionIncompletaException(string message, Exception innerException)
        : base(message, innerException) { }

    public GeneracionIncompletaException(IReadOnlyList<int> ofertasFallidas, ResumenGeneracion resumen)
        : base(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"No se generaron los cupos de {ofertasFallidas.Count} oferta(s): {string.Join(", ", ofertasFallidas)}."))
    {
        OfertasFallidas = ofertasFallidas;
        Resumen = resumen;
    }

    /// <summary>Ofertas cuya generación lanzó una excepción.</summary>
    public IReadOnlyList<int> OfertasFallidas { get; } = [];

    /// <summary>Lo que sí se generó en las demás ofertas.</summary>
    public ResumenGeneracion Resumen { get; } = ResumenGeneracion.Vacio;
}
