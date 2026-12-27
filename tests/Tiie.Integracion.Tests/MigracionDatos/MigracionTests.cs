using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tiie.Aplicacion.Puertos;
using Tiie.Dominio.Citas;
using Tiie.Dominio.Notificaciones;
using Tiie.Integracion.Tests.Infraestructura;
using Tiie.Migracion;
using Tiie.Migracion.Destino;

namespace Tiie.Integracion.Tests.MigracionDatos;

/// <summary>
/// tools/Tiie.Migracion de punta a punta (docs/14): una base de 2016 de ejemplo con el esquema real (esquema-2016.sql),
/// migrar, conciliar, repetir sin duplicar y encolar los avisos.
/// </summary>
public sealed class MigracionTests(FabricaTiie fabrica) : PruebaIntegracion(fabrica), IDisposable
{
    private const string BaseOrigen = "TIEDevPruebas";
    private const string Mapa = "0=Capturista,1=Supervisor,2=Administrador";

    private readonly DirectoryInfo _salida = Directory.CreateTempSubdirectory("tiie-migracion-");
    private readonly DateOnly _corte = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Mazatlan")).DateTime);

    private string Origen => new SqlConnectionStringBuilder(Fabrica.CadenaConexion) { InitialCatalog = BaseOrigen }.ConnectionString;

    private static string Curp(int n) => GeneradorCurp.Valida(9000 + n);

    public void Dispose() => _salida.Delete(recursive: true);

    private string Dia(int dias) => _corte.AddDays(dias).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private async Task CrearOrigenAsync()
    {
        SqlConnection.ClearAllPools();
        var master = new SqlConnectionStringBuilder(Fabrica.CadenaConexion) { InitialCatalog = "master" }.ConnectionString;
        await EjecutarAsync(master, $"""
            IF DB_ID('{BaseOrigen}') IS NOT NULL
            BEGIN
                ALTER DATABASE {BaseOrigen} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE {BaseOrigen};
            END;
            CREATE DATABASE {BaseOrigen};
            """);
        await EjecutarAsync(Origen, await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Origen", "esquema-2016.sql")));

        // En 2016 Celular y Email no admiten nulos: la cita sin correo lo tiene vacío. La herramienta no lee
        // EntidadId, MunicipioId, ModuloId, TramiteId, FechaNacimiento ni Sexo de la cita.
        static string FilaCita(int id, string? folio, string curp, string nombre, string apellido, string email, string estatus) =>
            $"({id}, {(folio is null ? "NULL" : $"'{folio}'")}, 25, 6, 1, 10, '{curp}', '{nombre}', '{apellido}', NULL, '2008-05-15', 'M', '', '{email}', '{estatus}', '2026-01-01')";

        await EjecutarAsync(Origen, $"""
            SET IDENTITY_INSERT dbo.Entidad ON;
            INSERT dbo.Entidad (EntidadId, Entidad, Estatus) VALUES (25, 'Sinaloa', 1);
            SET IDENTITY_INSERT dbo.Entidad OFF;

            SET IDENTITY_INSERT dbo.Municipio ON;
            INSERT dbo.Municipio (MunicipioId, EntidadId, Municipio) VALUES (6, 25, 'Culiacán'), (12, 25, 'Mazatlán');
            SET IDENTITY_INSERT dbo.Municipio OFF;

            SET IDENTITY_INSERT dbo.Modulo ON;
            INSERT dbo.Modulo (ModuloId, EntidadId, MunicipioId, Nombre, HorarioAtencion, Calle, NumExt, NumInt, Colonia, CodigoPostal, Poblacion, Telefono, Email, Estatus) VALUES
                (1, 25, 6, 'Culiacán Centro', 'Lunes a viernes de 8:00 a 15:00', 'Av. Obregón', '100', NULL, 'Centro', '80000', 'Culiacán', '6671234567', 'centro@example.com', 1),
                (2, 25, 12, 'Mazatlán', NULL, 'Av. del Mar', NULL, NULL, 'Centro', NULL, 'Mazatlán', NULL, NULL, 1),
                (3, 25, 99, 'Sin municipio', NULL, 'Calle', NULL, NULL, 'Colonia', '80000', NULL, NULL, NULL, 1);
            SET IDENTITY_INSERT dbo.Modulo OFF;

            SET IDENTITY_INSERT dbo.Tramite ON;
            INSERT dbo.Tramite (TramiteId, ModuloId, Nombre, Detalle, Costo, Notas, Requisitos, Estatus) VALUES
                (10, 1, 'Expedición de TIIE', 'Primera vez', 150, NULL, 'Acta de nacimiento', 1),
                (11, 2, 'EXPEDICION DE TIIE', 'Primera vez', 150, NULL, 'Acta de nacimiento', 1),
                (13, 1, 'Expedicion de TIIE', 'Primera vez', 150, NULL, 'Acta de nacimiento', 1),
                (21, 2, 'Reposición de TIIE', 'Extravío', 100, NULL, 'Denuncia', 1),
                (30, 3, 'Expedición de TIIE', NULL, NULL, NULL, NULL, 1),
                (40, 1, NULL, NULL, NULL, NULL, NULL, 1),
                (41, 1, 'Duplicado de TIIE', 'Por daño', 80, NULL, NULL, NULL);
            SET IDENTITY_INSERT dbo.Tramite OFF;

            SET IDENTITY_INSERT dbo.Horario ON;
            INSERT dbo.Horario (HorarioId, TramiteId, Hora, Turnos, Estatus, FechaModificacion) VALUES
                (100, 10, '09:00', 2, 1, '2026-01-01'), (101, 10, '14:00', 1, 1, '2026-01-01'), (102, 13, '09:00', 3, 1, '2026-01-01'),
                (110, 11, '10:00', 2, 1, '2026-01-01'), (210, 21, '10:00', 1, 1, '2026-01-01'), (211, 21, '05:00', 1, 1, '2026-01-01'),
                (300, 30, '09:00', 1, 1, '2026-01-01');
            SET IDENTITY_INSERT dbo.Horario OFF;

            SET IDENTITY_INSERT dbo.Cita ON;
            INSERT dbo.Cita (CitaId, Folio, EntidadId, MunicipioId, ModuloId, TramiteId, CURP, Nombre, ApellidoP, ApellidoM,
                             FechaNacimiento, Sexo, Celular, Email, Estatus, FechaCreacion) VALUES
                {FilaCita(1, "A-1", Curp(1), "Ana", "Gómez", "a1@example.com", "VIGENTE")},
                {FilaCita(2, "A-2", Curp(2), "Beto", "Ruiz", "a2@example.com", "VIGENTE")},
                {FilaCita(3, "A-3", Curp(2), "Beto", "Ruiz", "a3@example.com", "VIGENTE")},
                {FilaCita(4, "A-4", Curp(4), "Caro", "Paz", "a4@example.com", "VIGENTE")},
                {FilaCita(5, "A-5", "INVALIDA", "Dora", "Luna", "a5@example.com", "VIGENTE")},
                {FilaCita(6, "A-6", Curp(6), "Eli", "Mora", "a6@example.com", "VIGENTE")},
                {FilaCita(7, "A-7", Curp(7), "Fer", "Sol", "a7@example.com", "vigente ")},
                {FilaCita(8, "A-8", Curp(8), "Gil", "Rey", "", "VIGENTE")},
                {FilaCita(9, "A-9", Curp(9), "Hugo", "Vega", "a9@example.com", "CANCELADA")},
                {FilaCita(10, "A-10", Curp(10), "Iris", "Cano", "a10@example.com", "VIGENTE")},
                {FilaCita(11, "A-11", Curp(11), "Juan", "Ríos", "a11@example.com", "VIGENTE")},
                {FilaCita(12, null, Curp(12), "Luz", "Ibarra", "a12@example.com", "VIGENTE")},
                {FilaCita(13, "A-13", Curp(13), "Mia", "Ochoa", "a13@example.com", "VIGENTE")},
                {FilaCita(14, "A-14", Curp(14), "Nora", "Pinto", "a14@example.com", "VIGENTE")},
                {FilaCita(20, "P-20", Curp(20), "Kim", "Lara", "", "ATENDIDA")},
                {FilaCita(21, "P-21", Curp(21), "Leo", "Mar", "", "ATENDIDA")},
                {FilaCita(22, "P-22", Curp(22), "Max", "Nur", "", "CANCELADA")},
                {FilaCita(23, "P-23", Curp(23), "Noa", "Oro", "", "ATENDIDA")};
            SET IDENTITY_INSERT dbo.Cita OFF;

            -- La cita 13 no tiene fila en HorarioCita y la 14 tiene dos: ninguna se migra. El horario 999 no existe.
            INSERT dbo.HorarioCita (HorarioId, CitaID, FechaCita, Estatus) VALUES
                (100, 1, '{Dia(2)}', 0), (110, 2, '{Dia(2)}', 0), (110, 3, '{Dia(3)}', 0), (999, 4, '{Dia(3)}', 0),
                (101, 5, '{Dia(4)}', 0), (101, 6, '{Dia(4)}', 0), (101, 7, '{Dia(4)}', 0), (101, 8, '{Dia(4)}', 0),
                (100, 9, '{Dia(2)}', 0), (300, 10, '{Dia(2)}', 0), (102, 11, '{Dia(2)}', 0), (100, 12, '{Dia(3)}', 0),
                (100, 14, '{Dia(5)}', 0), (101, 14, '{Dia(3)}', 0),
                (100, 20, '{Dia(-40)}', 0), (102, 21, '{Dia(-40)}', 0), (110, 22, '{Dia(-10)}', 0), (999, 23, '{Dia(-10)}', 0);

            SET IDENTITY_INSERT dbo.Usuario ON;
            INSERT dbo.Usuario (UsuarioId, Username, Nombre, ApellidoP, ApellidoM, Email, Contraseña, Tipo, ModuloId, Estatus, FechaModificacion) VALUES
                (1, 'admin.anterior', 'Ana', 'Gómez', NULL, 'admin.anterior@example.com', 'x', 2, NULL, 1, '2026-01-01'),
                (2, 'captura1', 'Luis', 'Pérez', NULL, 'captura1@example.com', 'x', 0, 1, 1, '2026-01-01'),
                (3, 'baja', 'Raúl', 'Soto', NULL, 'baja@example.com', 'x', 0, 1, 0, '2026-01-01'),
                (4, 'sin.correo', 'Iris', 'Paz', NULL, NULL, 'x', 1, 1, 1, '2026-01-01');
            SET IDENTITY_INSERT dbo.Usuario OFF;
            """);
    }

    private static async Task EjecutarAsync(string cadena, string sql)
    {
        await using var conexion = new SqlConnection(cadena);
        await conexion.OpenAsync();
        await using var comando = new SqlCommand(sql, conexion);
        await comando.ExecuteNonQueryAsync();
    }

    private async Task<(int Codigo, string Salida)> TiieMigracionAsync(params string[] args)
    {
        using var salida = new StringWriter();
        using var errores = new StringWriter();
        var codigo = await Consola.EjecutarAsync(args, salida, errores, CancellationToken.None);
        return (codigo, salida + errores.ToString());
    }

    private string Decisiones()
    {
        var ruta = Path.Combine(_salida.FullName, "decisiones-duplicados.csv");
        File.WriteAllLines(ruta, ["Curp,FolioConservar", $"{Curp(2)},A-3"]);
        return ruta;
    }

    private Task<(int, string)> MigrarAsync() => TiieMigracionAsync(
        "migrar", "--origen", Origen, "--destino", Fabrica.CadenaConexion, "--fecha-corte", Dia(0), "--mapa-roles", Mapa,
        "--decisiones", Decisiones(), "--llaves-locales", "--salida", _salida.FullName);

    private Task<(int, string)> ConciliarAsync() => TiieMigracionAsync(
        "conciliar", "--origen", Origen, "--destino", Fabrica.CadenaConexion, "--fecha-corte", Dia(0), "--mapa-roles", Mapa,
        "--decisiones", Decisiones(), "--salida", _salida.FullName);

    [Fact]
    public async Task Migra_catalogos_citas_futuras_historicos_y_usuarios_y_la_conciliacion_cuadra()
    {
        await CrearOrigenAsync();

        var (codigo, salida) = await MigrarAsync();

        codigo.ShouldBe(0, salida);
        var ofertas = await ConDbAsync(db => db.Ofertas.AsNoTracking().Include(o => o.Modulo).Include(o => o.TipoTramite).Include(o => o.Plantilla)
            .Where(o => o.IdAnterior != null).ToListAsync());
        ofertas.Select(o => o.IdAnterior).Order().ShouldBe([10, 11, 21, 40, 41]);
        ofertas.Select(o => o.TipoTramiteId).Distinct().Count().ShouldBe(4);
        // Sin nombre o con Estatus NULL en 2016 la oferta se migra inactiva y se reporta en tramites.csv.
        var sinNombre = ofertas.Single(o => o.IdAnterior == 40);
        (sinNombre.TipoTramite.Nombre, sinNombre.Activo).ShouldBe(("Trámite sin nombre 40", false));
        ofertas.Single(o => o.IdAnterior == 41).Activo.ShouldBeFalse();
        ofertas.Single(o => o.IdAnterior == 11).Modulo.CodigoPostal.ShouldBe("00000");
        ofertas.Single(o => o.IdAnterior == 10).Modulo.HorarioAtencion.ShouldBe("Lunes a viernes de 8:00 a 15:00");

        // El trámite 13 se fusionó con el 10: su horario de 3 turnos queda en la oferta del 10.
        var expedicion = ofertas.Single(o => o.IdAnterior == 10).Plantilla;
        expedicion.Single(p => p.DiaSemana == DayOfWeek.Monday && p.Hora == new TimeOnly(9, 0)).Turnos.ShouldBe((byte)3);
        expedicion.ShouldContain(p => p.DiaSemana == DayOfWeek.Saturday && p.Hora == new TimeOnly(9, 0));
        ofertas.Single(o => o.IdAnterior == 21).Plantilla.ShouldNotContain(p => p.DiaSemana == DayOfWeek.Saturday);

        var citas = await ConDbAsync(db => db.Citas.AsNoTracking().Include(c => c.Cupo).Include(c => c.Solicitante)
            .Where(c => c.FolioAnterior != null).ToListAsync());
        // La cita 12 no tiene folio en 2016: su CitaId, con prefijo, queda como folio anterior.
        citas.Select(c => c.FolioAnterior).Order(StringComparer.Ordinal)
            .ShouldBe(["A-1", "A-11", "A-3", "A-5", "A-6", "A-7", "A-8", "SIN-FOLIO-12"]);
        citas.ShouldAllBe(c => c.Estado == EstadoCita.Agendada && c.Origen == OrigenCita.Migracion && c.AvisoAceptadoEn == null);
        citas.Single(c => c.FolioAnterior == "A-5").Solicitante.Curp.ShouldBeNull();
        var sobrecupo = citas.Single(c => c.FolioAnterior == "A-6").Cupo;
        (sobrecupo.Capacidad, sobrecupo.Ocupados).ShouldBe(((short)4, (short)4));

        // El token protegido se puede recuperar con las mismas llaves y corresponde a su hash.
        await using (var servicios = Servicios.Crear(Fabrica.CadenaConexion))
        {
            var tokens = servicios.GetRequiredService<ITokensCita>();
            var cita = citas.First();
            tokens.Hash(tokens.Recuperar(cita.TokenProtegido)!).ShouldBe(cita.TokenHash);
        }

        var historico = await ConDbAsync(db => db.HistoricoCitas.SumAsync(h => h.Total));
        historico.ShouldBe(3);
        var usuarios = await ConDbAsync(db => db.Users.AsNoTracking().Include(u => u.Modulos).OrderBy(u => u.UserName).ToListAsync());
        usuarios.Select(u => u.UserName).ShouldBe(["admin.anterior", "captura1"]);
        usuarios.ShouldAllBe(u => u.PasswordHash == null && !u.EmailConfirmed);
        usuarios.Single(u => u.UserName == "captura1").Modulos.ShouldHaveSingleItem();

        File.ReadAllText(Path.Combine(_salida.FullName, "duplicados-curp.csv")).ShouldContain("Se conserva");
        var excepciones = File.ReadAllLines(Path.Combine(_salida.FullName, "excepciones.csv"));
        excepciones.ShouldContain(l => l.StartsWith("A-4,", StringComparison.Ordinal));
        excepciones.ShouldContain(l => l.StartsWith("A-13,,No tiene fecha en HorarioCita (registrada el 2026-01-01)", StringComparison.Ordinal));
        excepciones.ShouldContain(l => l.StartsWith($"A-14,{Dia(5)},Tiene 2 fechas en HorarioCita", StringComparison.Ordinal));
        var tramites = File.ReadAllText(Path.Combine(_salida.FullName, "tramites.csv"));
        tramites.ShouldContain("«Trámite sin nombre 40»");
        tramites.ShouldContain("41,Duplicado de TIIE,1,Estatus vacío en 2016");
        File.ReadAllText(Path.Combine(_salida.FullName, "horas-sospechosas.csv")).ShouldContain("05:00");

        var (conciliado, detalle) = await ConciliarAsync();
        conciliado.ShouldBe(0, detalle);
        detalle.ShouldNotContain("DIFERENCIA");
        detalle.ShouldContain("Citas vigentes sin fecha");
    }

    [Fact]
    public async Task Repetir_la_migracion_no_duplica_y_los_avisos_se_encolan_una_sola_vez()
    {
        await CrearOrigenAsync();
        (await MigrarAsync()).Item1.ShouldBe(0);

        var (codigo, salida) = await MigrarAsync();

        codigo.ShouldBe(0, salida);
        salida.ShouldContain("0 migradas, 8 ya estaban");
        (await ConDbAsync(db => db.Citas.CountAsync())).ShouldBe(8);
        (await ConDbAsync(db => db.Cupos.Where(c => c.Ocupados > 0).SumAsync(c => (int)c.Ocupados))).ShouldBe(8);
        (await ConDbAsync(db => db.Modulos.CountAsync())).ShouldBe(2);
        (await ConciliarAsync()).Item1.ShouldBe(0);

        (await TiieMigracionAsync("avisar", "--destino", Fabrica.CadenaConexion)).Item2.ShouldContain("7 avisos");
        (await TiieMigracionAsync("avisar", "--destino", Fabrica.CadenaConexion)).Item2.ShouldContain("0 avisos");
        (await ConDbAsync(db => db.Notificaciones.CountAsync(n => n.Tipo == TipoNotificacion.AvisoMigracion))).ShouldBe(7);
    }

    [Fact]
    public async Task Un_modulo_con_Estatus_vacio_que_operacion_activa_en_el_panel_no_detiene_la_conciliacion()
    {
        await CrearOrigenAsync();
        await EjecutarAsync(Origen, """
            SET IDENTITY_INSERT dbo.Modulo ON;
            INSERT dbo.Modulo (ModuloId, EntidadId, MunicipioId, Nombre, HorarioAtencion, Calle, NumExt, NumInt, Colonia, CodigoPostal, Poblacion, Telefono, Email, Estatus)
            VALUES (4, 25, 6, 'Culiacán Norte', NULL, 'Av. Patria', '5', NULL, 'Norte', '80100', 'Culiacán', NULL, NULL, NULL);
            SET IDENTITY_INSERT dbo.Modulo OFF;
            """);
        (await MigrarAsync()).Item1.ShouldBe(0);

        // modulos.csv pide activarlo en el panel si estaba en servicio.
        await ConDbAsync(db => db.Modulos.Where(m => m.IdAnterior == 4).ExecuteUpdateAsync(s => s.SetProperty(m => m.Activo, true)));
        var (codigo, detalle) = await ConciliarAsync();

        codigo.ShouldBe(0, detalle);
        detalle.ShouldNotContain("DIFERENCIA");
        detalle.ShouldContain("Módulos inactivos en el plan activados en el panel: origen 1, esperado 1, destino 1");
    }

    [Fact]
    public async Task Repetir_la_migracion_despues_de_renombrar_un_tipo_en_el_panel_no_lo_vuelve_a_crear()
    {
        await CrearOrigenAsync();
        (await MigrarAsync()).Item1.ShouldBe(0);
        var tipos = await ConDbAsync(db => db.TiposTramite.CountAsync());

        // tramites.csv pide ponerle nombre en el panel al trámite 40, que no lo tenía en 2016.
        await ConDbAsync(db => db.TiposTramite.Where(t => t.Nombre == "Trámite sin nombre 40")
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Nombre, "Duplicado de constancia")));
        var (codigo, salida) = await MigrarAsync();

        codigo.ShouldBe(0, salida);
        (await ConDbAsync(db => db.TiposTramite.CountAsync())).ShouldBe(tipos);
        (await ConDbAsync(db => db.TiposTramite.AnyAsync(t => t.Nombre == "Trámite sin nombre 40"))).ShouldBeFalse();
        (await ConDbAsync(db => db.Ofertas.Where(o => o.IdAnterior == 40).Select(o => o.TipoTramite.Nombre).SingleAsync()))
            .ShouldBe("Duplicado de constancia");
    }

    [Fact]
    public async Task Sin_llaves_compartidas_ni_mapa_de_roles_completo_no_escribe_nada()
    {
        await CrearOrigenAsync();

        var (sinLlaves, mensaje) = await TiieMigracionAsync(
            "migrar", "--origen", Origen, "--destino", Fabrica.CadenaConexion, "--fecha-corte", Dia(0), "--mapa-roles", Mapa);
        var (sinRol, mensajeRol) = await TiieMigracionAsync(
            "migrar", "--origen", Origen, "--destino", Fabrica.CadenaConexion, "--fecha-corte", Dia(0), "--mapa-roles", "0=Capturista",
            "--llaves-locales", "--salida", _salida.FullName);

        sinLlaves.ShouldBe(2);
        mensaje.ShouldContain("DataProtection__BlobUri");
        sinRol.ShouldBe(2);
        mensajeRol.ShouldContain("no cubre los valores de Usuario.Tipo: 1, 2");
        (await ConDbAsync(db => db.Modulos.CountAsync())).ShouldBe(0);
    }

    [Fact]
    public async Task Analizar_detecta_que_el_origen_no_tiene_el_esquema_de_2016()
    {
        await CrearOrigenAsync();
        await EjecutarAsync(Origen, "ALTER TABLE dbo.Modulo DROP COLUMN Poblacion;");

        var (codigo, salida) = await TiieMigracionAsync("analizar", "--origen", Origen, "--salida", _salida.FullName);

        codigo.ShouldBe(1);
        salida.ShouldContain("Modulo.Poblacion");
    }

    [Fact]
    public async Task Analizar_genera_los_reportes_sin_escribir_en_la_version_2()
    {
        await CrearOrigenAsync();

        var (codigo, salida) = await TiieMigracionAsync("analizar", "--origen", Origen, "--fecha-corte", Dia(0), "--salida", _salida.FullName);

        codigo.ShouldBe(0, salida);
        salida.ShouldContain("Valores de Usuario.Tipo en usuarios activos: 0 (1 usuarios), 1 (1 usuarios), 2 (1 usuarios)");
        File.Exists(Path.Combine(_salida.FullName, "duplicados-curp.csv")).ShouldBeTrue();
        (await ConDbAsync(db => db.Modulos.CountAsync())).ShouldBe(0);
    }
}
