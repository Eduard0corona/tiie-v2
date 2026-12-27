using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tiie.Infraestructura.Datos.Configuraciones;

internal sealed class LlaveDataProtectionConfiguracion : IEntityTypeConfiguration<DataProtectionKey>
{
    public void Configure(EntityTypeBuilder<DataProtectionKey> b)
    {
        b.ToTable("LlaveDataProtection");
        b.Property(l => l.Id).HasColumnName("LlaveDataProtectionId");
        b.Property(l => l.FriendlyName).HasMaxLength(100);
    }
}
