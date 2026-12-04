using Microsoft.EntityFrameworkCore;
using VisagCompras.Api.Ordenes;
using VisagCompras.Api.Proveedores;
using VisagCompras.Api.Usuarios;

namespace VisagCompras.Api.Datos;

public class ComprasContexto(DbContextOptions<ComprasContexto> opciones) : DbContext(opciones)
{
    public const string Esquema = "compras";

    public DbSet<Proveedor> Proveedores => Set<Proveedor>();
    public DbSet<Orden> Ordenes => Set<Orden>();
    public DbSet<Usuario> Usuarios => Set<Usuario>();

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

        modelo.Entity<Orden>(o =>
        {
            o.ToTable("ordenes", t => t.HasCheckConstraint("ck_ordenes_estado", "estado IN ('borrador', 'enviada', 'recibida', 'cancelada')"));
            o.Property(x => x.Estado)
                .HasMaxLength(10)
                .HasConversion(estado => estado.ToString().ToLowerInvariant(), texto => Enum.Parse<EstadoOrden>(texto, true));
            o.Property(x => x.Notas).HasMaxLength(500);
            o.Property(x => x.CreadaPor).HasMaxLength(60);
            o.Property(x => x.EnviadaPor).HasMaxLength(60);
            o.Property(x => x.RecibidaPor).HasMaxLength(60);
            o.Property(x => x.CanceladaPor).HasMaxLength(60);
            o.HasOne(x => x.Proveedor).WithMany().HasForeignKey(x => x.ProveedorId).OnDelete(DeleteBehavior.Restrict);
            o.HasMany(x => x.Lineas).WithOne().HasForeignKey(l => l.OrdenId).OnDelete(DeleteBehavior.Cascade);
            o.Navigation(x => x.Lineas).UsePropertyAccessMode(PropertyAccessMode.Field);
            o.HasIndex(x => x.Estado);
            o.Ignore(x => x.Numero);
            o.Ignore(x => x.Unidades);
            o.Ignore(x => x.Total);
        });

        modelo.Entity<LineaOrden>(l =>
        {
            l.ToTable("lineas_orden", t =>
            {
                t.HasCheckConstraint("ck_lineas_orden_cantidad", "cantidad BETWEEN 1 AND 10000");
                t.HasCheckConstraint("ck_lineas_orden_costo", "costo_unitario > 0");
            });
            l.Property(x => x.ProductoId).HasMaxLength(10);
            l.Property(x => x.ProductoNombre).HasMaxLength(120);
            l.Property(x => x.TallaNombre).HasMaxLength(25);
            l.HasIndex(x => new { x.OrdenId, x.ProductoId, x.TallaId }).IsUnique().AreNullsDistinct(false);
            l.HasIndex(x => x.ProductoId);
            l.Ignore(x => x.Subtotal);
        });

        modelo.Entity<Usuario>(u =>
        {
            u.ToTable("usuarios", t => t.HasCheckConstraint("ck_usuarios_rol", "rol IN ('administrador', 'comprador')"));
            u.Property(x => x.Nombre).HasMaxLength(80);
            u.Property(x => x.Correo).HasMaxLength(60);
            u.Property(x => x.Rol).HasMaxLength(15);
            u.Property(x => x.ClaveHash).HasMaxLength(200);
            u.HasIndex(x => x.Correo).IsUnique();
        });
    }
}
