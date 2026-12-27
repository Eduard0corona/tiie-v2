using System.Globalization;

namespace Tiie.Migracion.Origen;

// Filas de la base de 2016 tal como las lee LectorOrigen. Los nombres siguen esquema-2016.sql salvo los
// apellidos, que van completos; los tipos ya vienen convertidos a los de la versión 2.
// Un Activo vacío es un Estatus NULL en 2016 (Modulo y Tramite lo admiten): el plan decide qué hacer con él.

public sealed record EntidadOrigen(int EntidadId, string Nombre, bool Activo);

public sealed record MunicipioOrigen(int MunicipioId, int EntidadId, string Nombre);

public sealed record ModuloOrigen(
    int ModuloId,
    int? MunicipioId,
    string? Nombre,
    string? Calle,
    string? NumExt,
    string? NumInt,
    string? Colonia,
    string? CodigoPostal,
    string? Poblacion,
    string? Telefono,
    string? Email,
    string? HorarioAtencion,
    bool? Activo);

public sealed record TramiteOrigen(
    int TramiteId,
    int? ModuloId,
    string? Nombre,
    string? Detalle,
    decimal? Costo,
    string? Notas,
    string? Requisitos,
    bool? Activo);

public sealed record HorarioOrigen(int HorarioId, int TramiteId, TimeOnly Hora, int Turnos, bool Activo);

/// <summary>Cita con su horario. <see cref="HorarioId"/> vacío: la cita no tiene horario o el horario ya no existe.</summary>
/// <param name="FechaCita">La más reciente de sus filas en HorarioCita.</param>
/// <param name="FechasEnHorarioCita">Filas con fecha que tiene en HorarioCita; con más de una no se sabe cuál es la vigente.</param>
public sealed record CitaOrigen(
    int CitaId,
    string Folio,
    string? Curp,
    string Nombre,
    string ApellidoPaterno,
    string? ApellidoMaterno,
    string? Celular,
    string? Email,
    DateOnly FechaCita,
    string Estatus,
    DateTime? FechaCreacion,
    int? HorarioId,
    int? TramiteId,
    TimeOnly? Hora,
    int FechasEnHorarioCita)
{
    /// <summary>
    /// Folio anterior de la cita. Sin folio en 2016 se usa el CitaId con un prefijo: con él mide más de los 13
    /// caracteres de <c>Cita.Folio</c> y no puede coincidir con el folio real de otra cita.
    /// </summary>
    public static string FolioAnterior(string? folio, int citaId) =>
        folio ?? "SIN-FOLIO-" + citaId.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Cita VIGENTE sin ninguna fecha en HorarioCita: no se puede migrar y se reporta.</summary>
public sealed record CitaSinFecha(int CitaId, string Folio, DateTime FechaCreacion);

/// <summary>Total de citas anteriores al corte por fecha y trámite. <see cref="TramiteId"/> vacío: sin horario.</summary>
public sealed record TotalHistorico(DateOnly Fecha, int? TramiteId, int Total);

public sealed record UsuarioOrigen(
    int UsuarioId,
    string Usuario,
    string? Nombre,
    string? ApellidoPaterno,
    string? ApellidoMaterno,
    string? Email,
    int Tipo,
    int? ModuloId,
    bool Activo);

/// <summary>Todo lo que la migración necesita de la base anterior.</summary>
public sealed record DatosOrigen(
    IReadOnlyList<EntidadOrigen> Entidades,
    IReadOnlyList<MunicipioOrigen> Municipios,
    IReadOnlyList<ModuloOrigen> Modulos,
    IReadOnlyList<TramiteOrigen> Tramites,
    IReadOnlyList<HorarioOrigen> Horarios,
    IReadOnlyList<CitaOrigen> CitasVigentes,
    IReadOnlyList<CitaSinFecha> CitasSinFecha,
    IReadOnlyList<TotalHistorico> Historicos,
    IReadOnlyList<UsuarioOrigen> Usuarios);
