using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Tiie.Integracion.Tests.Infraestructura;
using Tiie.Web.Errores;

namespace Tiie.Integracion.Tests.Errores;

/// <summary>El log de un error inesperado no debe guardar el token del enlace de la cita (docs/11).</summary>
public sealed class ManejadorExcepcionesTests
{
    /// <summary>Del largo de un token de 256 bits en base64url; se arma en tiempo de ejecución para que el escaneo de secretos no lo confunda con una clave.</summary>
    private static readonly string Token = string.Concat(Enumerable.Repeat("AbC0-_", 7)) + "x";

    [Fact]
    public async Task RN16_un_error_inesperado_en_el_enlace_de_la_cita_se_registra_sin_el_token()
    {
        var logs = new LogsEnMemoria();
        using var fabricaLogs = LoggerFactory.Create(l => l.AddProvider(logs));
        var manejador = new ManejadorExcepciones(new ProblemasSinEscribir(), fabricaLogs.CreateLogger<ManejadorExcepciones>());
        var contexto = new DefaultHttpContext();
        contexto.Request.Method = "GET";
        contexto.Request.Path = $"/mi-cita/{Token}";

        await manejador.TryHandleAsync(contexto, new InvalidOperationException("Falla de la base"), CancellationToken.None);

        contexto.Response.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var mensaje = logs.Mensajes.ShouldHaveSingleItem();
        mensaje.ShouldContain("GET /mi-cita/{token}");
        mensaje.ShouldNotContain(Token);
    }

    [Fact]
    public async Task Un_error_inesperado_en_otra_ruta_se_registra_con_la_ruta_completa()
    {
        var logs = new LogsEnMemoria();
        using var fabricaLogs = LoggerFactory.Create(l => l.AddProvider(logs));
        var manejador = new ManejadorExcepciones(new ProblemasSinEscribir(), fabricaLogs.CreateLogger<ManejadorExcepciones>());
        var contexto = new DefaultHttpContext();
        contexto.Request.Method = "POST";
        contexto.Request.Path = "/api/admin/citas/15/asistencia";

        await manejador.TryHandleAsync(contexto, new InvalidOperationException("Falla de la base"), CancellationToken.None);

        logs.Mensajes.ShouldHaveSingleItem().ShouldContain("POST /api/admin/citas/15/asistencia");
    }

    private sealed class ProblemasSinEscribir : IProblemDetailsService
    {
        public ValueTask WriteAsync(ProblemDetailsContext context) => ValueTask.CompletedTask;
        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context) => ValueTask.FromResult(true);
    }
}
