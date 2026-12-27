using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tiie.Infraestructura.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class LlavesDataProtectionEnLaBase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LlaveDataProtection",
                schema: "dbo",
                columns: table => new
                {
                    LlaveDataProtectionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FriendlyName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Xml = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlaveDataProtection", x => x.LlaveDataProtectionId);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LlaveDataProtection",
                schema: "dbo");
        }
    }
}
