using Microsoft.EntityFrameworkCore;
using VisagCompras.Api.Proveedores;

namespace VisagCompras.Api.Datos;

public class ComprasContexto(DbContextOptions<ComprasContexto> opciones) : DbContext(opciones)
{
    public const string Esquema = "compras";

    public DbSet<Proveedor> Proveedores => Set<Proveedor>();

    protected override void OnModelCreating(ModelBuilder modelo)
    {
        modelo.HasDefaultSchema(Esquema);
        modelo.Entity<Proveedor>(p =>
        {
            p.Property(x => x.Nombre).HasMaxLength(120);
            p.Property(x => x.Nit).HasMaxLength(20);
            p.Property(x => x.Telefono).HasMaxLength(20);
            p.Property(x => x.Correo).HasMaxLength(120);
            p.HasIndex(x => x.Nit).IsUnique();
        });
    }
}
