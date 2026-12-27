using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tiie.Infraestructura.Datos.Migraciones
{
    /// <summary>
    /// El personal abrió un cupo que cerraban un bloqueo o la plantilla (docs/03#generación-de-cupos). Solo agrega
    /// una columna con valor por omisión: el código anterior la ignora y sigue funcionando.
    /// </summary>
    public partial class CupoAperturaManual : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AperturaManual",
                schema: "dbo",
                table: "Cupo",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AperturaManual",
                schema: "dbo",
                table: "Cupo");
        }
    }
}
