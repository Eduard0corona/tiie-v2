namespace Tiie.Aplicacion.Puertos;

/// <summary>Hojas de cálculo de los reportes (RF-17).</summary>
public interface IGeneradorExcel
{
    byte[] Reporte(DocumentoReporte reporte);
}

/// <summary>Contenido de un reporte, independiente del formato de salida.</summary>
public sealed record DocumentoReporte(
    string Titulo,
    IReadOnlyList<string> Filtros,
    IReadOnlyList<string> Columnas,
    IReadOnlyList<IReadOnlyList<string>> Filas,
    DateTimeOffset GeneradoEn);
