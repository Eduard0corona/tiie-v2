namespace Tiie.Dominio.Agenda;

/// <summary>
/// Lugares de una oferta en una fecha y hora. <see cref="Ocupados"/> solo cambia con un UPDATE
/// condicional dentro de la transacción de la cita (RN-02, ADR 0004).
/// </summary>
public sealed class Cupo
{
    public int CupoId { get; set; }
    public int OfertaId { get; set; }
    public Oferta Oferta { get; set; } = null!;
    public DateOnly Fecha { get; set; }
    public TimeOnly Hora { get; set; }
    public short Capacidad { get; set; }
    public short Ocupados { get; set; }
    /// <summary>
    /// No acepta reservas. Lo cierran un bloqueo, el personal o el generador cuando la hora sale de la plantilla;
    /// <see cref="CierreManual"/> y <see cref="FueraDePlantilla"/> dicen cuál, para que quitar un bloqueo no reabra lo demás.
    /// </summary>
    public bool Cerrado { get; set; }
    /// <summary>El personal lo cerró desde el panel: solo el personal lo reabre.</summary>
    public bool CierreManual { get; set; }
    /// <summary>Su hora ya no está en la plantilla; el generador lo reabre si la hora vuelve.</summary>
    public bool FueraDePlantilla { get; set; }
    /// <summary>
    /// El personal lo abrió aunque un bloqueo o la plantilla lo cerraban: el generador no lo borra ni lo cierra.
    /// Un bloqueo nuevo sí lo cierra; «Volver a la plantilla» lo deja como lo dejarían el bloqueo y la plantilla.
    /// </summary>
    public bool AperturaManual { get; set; }
    /// <summary>El personal ajustó la capacidad: el generador ya no la cambia al aplicar la plantilla.</summary>
    public bool CapacidadManual { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
