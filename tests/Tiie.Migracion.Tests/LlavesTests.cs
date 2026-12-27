using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tiie.Infraestructura.Llaves;
using Tiie.Migracion.Destino;

namespace Tiie.Migracion.Tests;

/// <summary>Dónde se guardan las llaves de Data Protection según la configuración (ADR 0009). No se conecta a nada.</summary>
public sealed class LlavesTests
{
    private const string Llave = "https://kv-prueba.vault.azure.net/keys/dataprotection";
    private const string Blob = "https://stprueba.blob.core.windows.net/dataprotection/llaves.xml";

    private static KeyManagementOptions Opciones(string? blob, string? llave)
    {
        using var servicios = Servicios.Crear("Server=sin-conexion;Database=x",
            [new("DataProtection:BlobUri", blob), new("DataProtection:KeyUri", llave)]);
        return servicios.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
    }

    [Fact]
    public void Con_solo_la_llave_de_Key_Vault_se_guardan_en_la_base_y_cifradas()
    {
        var opciones = Opciones(null, Llave);

        opciones.XmlRepository.ShouldNotBeNull().GetType().Name.ShouldStartWith("EntityFrameworkCoreXmlRepository");
        opciones.XmlEncryptor.ShouldNotBeNull().GetType().Name.ShouldBe("AzureKeyVaultXmlEncryptor");
    }

    [Fact]
    public void Con_blob_se_guardan_en_Storage_y_cifradas()
    {
        var opciones = Opciones(Blob, Llave);

        opciones.XmlRepository.ShouldNotBeNull().GetType().Name.ShouldBe("AzureBlobXmlRepository");
        opciones.XmlEncryptor.ShouldNotBeNull();
    }

    [Fact]
    public void Sin_configurar_quedan_en_el_perfil_local() => Opciones(null, null).XmlRepository.ShouldBeNull();

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(Blob, null, false)]
    [InlineData(null, Llave, true)]
    [InlineData(Blob, Llave, true)]
    public void Nunca_se_comparten_sin_la_llave_que_las_cifra(string? blob, string? llave, bool configurado) =>
        new OpcionesDataProtection { BlobUri = blob, KeyUri = llave }.Configurado.ShouldBe(configurado);
}
