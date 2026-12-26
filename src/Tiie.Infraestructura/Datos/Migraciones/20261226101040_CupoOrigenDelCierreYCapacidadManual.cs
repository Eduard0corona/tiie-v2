using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tiie.Infraestructura.Datos.Migraciones
{
    /// <summary>
    /// Por qué está cerrado un cupo y si su capacidad la fijó el personal (docs/03#generación-de-cupos). Solo agrega
    /// columnas con valor por omisión: el código anterior sigue funcionando y trata todo cierre como de bloqueo.
    /// </summary>
    public partial class CupoOrigenDelCierreYCapacidadManual : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CapacidadManual",
                schema: "dbo",
                table: "Cupo",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CierreManual",
                schema: "dbo",
                table: "Cupo",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "FueraDePlantilla",
                schema: "dbo",
                table: "Cupo",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Cierres anteriores a estas columnas. Si la hora ya no está en la plantilla, lo cerró el generador
            // (1900-01-01 fue lunes, así que la expresión da el DayOfWeek de .NET sin depender de @@DATEFIRST).
            migrationBuilder.Sql("""
                UPDATE c SET FueraDePlantilla = 1
                FROM dbo.Cupo AS c
                WHERE c.Cerrado = 1
                  AND NOT EXISTS (SELECT 1 FROM dbo.PlantillaHorario AS p
                                  WHERE p.OfertaId = c.OfertaId AND p.Hora = c.Hora
                                    AND p.DiaSemana = (DATEDIFF(day, '19000101', c.Fecha) + 1) % 7);
                """);
            // Si ningún bloqueo lo cubre, lo cerró el personal.
            migrationBuilder.Sql("""
                UPDATE c SET CierreManual = 1
                FROM dbo.Cupo AS c
                JOIN dbo.Oferta AS o ON o.OfertaId = c.OfertaId
                WHERE c.Cerrado = 1 AND c.FueraDePlantilla = 0
                  AND NOT EXISTS (SELECT 1 FROM dbo.Bloqueo AS b
                                  WHERE b.Desde <= c.Fecha AND b.Hasta >= c.Fecha
                                    AND ((b.ModuloId IS NULL AND b.OfertaId IS NULL) OR b.ModuloId = o.ModuloId OR b.OfertaId = c.OfertaId));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CapacidadManual",
                schema: "dbo",
                table: "Cupo");

            migrationBuilder.DropColumn(
                name: "CierreManual",
                schema: "dbo",
                table: "Cupo");

            migrationBuilder.DropColumn(
                name: "FueraDePlantilla",
                schema: "dbo",
                table: "Cupo");
        }
    }
}
