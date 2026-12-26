using Azure;
using Azure.Communication.Email;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tiie.Aplicacion.Puertos;
using Tiie.Infraestructura.Correo;

namespace Tiie.Integracion.Tests.Correo;

/// <summary>El rechazo del proveedor llega a los logs del envío: no debe llevar el destinatario (docs/11).</summary>
public sealed class CorreoAcsTests
{
    private const string Destinatario = "ana.gomez@example.com";

    [Fact]
    public async Task El_rechazo_de_Communication_Services_conserva_el_codigo_pero_no_el_destinatario()
    {
        var correo = new CorreoAcs(
            new ClienteQueRechaza(),
            Options.Create(new OpcionesCorreo { Remitente = "citas@example.com" }),
            NullLogger<CorreoAcs>.Instance);

        var error = await Should.ThrowAsync<CorreoNoEnviadoException>(() =>
            correo.EnviarAsync(new MensajeCorreo(Destinatario, "Asunto", "<p>Hola</p>", "Hola"), CancellationToken.None));

        error.Message.ShouldContain("400 InvalidRecipient");
        // Los logs de quien llama incluyen la excepción completa, con sus internas.
        error.ToString().ShouldNotContain(Destinatario);
    }

    /// <summary>Como Communication Services: el mensaje del error repite la dirección rechazada.</summary>
    private sealed class ClienteQueRechaza : EmailClient
    {
        public override Task<EmailSendOperation> SendAsync(
            WaitUntil wait, EmailMessage message, CancellationToken cancellationToken = default) =>
            throw new RequestFailedException(400, $"Invalid email recipient: {Destinatario}", "InvalidRecipient", null);
    }
}
