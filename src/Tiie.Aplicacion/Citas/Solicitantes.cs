using Microsoft.EntityFrameworkCore;
using Tiie.Aplicacion.Puertos;
using Tiie.Dominio.Solicitantes;

namespace Tiie.Aplicacion.Citas;

/// <summary>Datos personales capturados en una reserva (en línea o en ventanilla).</summary>
public sealed record DatosSolicitante(
    string Nombre, string ApellidoPaterno, string? ApellidoMaterno, string? Celular, string? Correo);

public static class Solicitantes
{
    /// <summary>
    /// Busca al solicitante por su CURP y actualiza sus datos con los de esta reserva, o lo crea (RN-15). El contacto
    /// es solo el que se capturó ahora, aunque venga vacío: cualquiera que conozca una CURP puede reservar con ella,
    /// así que un correo de una reserva anterior no recibe los avisos ni el enlace de la nueva cita (RF-10).
    /// </summary>
    public static async Task<Solicitante> ObtenerOActualizarAsync(
        ITiieDb db, DatosCurp curp, DatosSolicitante datos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(curp);
        ArgumentNullException.ThrowIfNull(datos);

        var solicitante = await db.Solicitantes.SingleOrDefaultAsync(s => s.Curp == curp.Curp, ct);
        if (solicitante is null)
        {
            solicitante = new Solicitante
            {
                Curp = curp.Curp,
                Nombre = datos.Nombre.Trim(),
                ApellidoPaterno = datos.ApellidoPaterno.Trim(),
            };
            db.Solicitantes.Add(solicitante);
        }

        solicitante.Nombre = datos.Nombre.Trim();
        solicitante.ApellidoPaterno = datos.ApellidoPaterno.Trim();
        solicitante.ApellidoMaterno = string.IsNullOrWhiteSpace(datos.ApellidoMaterno) ? null : datos.ApellidoMaterno.Trim();
        solicitante.FechaNacimiento = curp.FechaNacimiento;
        solicitante.Sexo = curp.Sexo;
        solicitante.Celular = string.IsNullOrWhiteSpace(datos.Celular) ? null : datos.Celular.Trim();
        solicitante.Correo = string.IsNullOrWhiteSpace(datos.Correo) ? null : datos.Correo.Trim();
        return solicitante;
    }
}
