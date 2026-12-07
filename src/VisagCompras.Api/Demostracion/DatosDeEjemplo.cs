using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using VisagCompras.Api.Datos;
using VisagCompras.Api.Ordenes;
using VisagCompras.Api.Proveedores;
using VisagCompras.Api.Usuarios;

namespace VisagCompras.Api.Demostracion;

public static class DatosDeEjemplo
{
    private const long CostoSinPrecio = 25_000;

    private static readonly Proveedor[] Proveedores =
    [
        new() { Nombre = "Textiles Andinos S.A.S.", Nit = "901234567-7", Telefono = "601 555 0101", Correo = "ventas@textilesandinos.test" },
        new() { Nombre = "Calzado del Valle S.A.S.", Nit = "900765432-6", Telefono = "602 555 0102", Correo = "pedidos@calzadodelvalle.test" },
        new() { Nombre = "Accesorios Urbanos Ltda.", Nit = "830456789-0" },
    ];

    public static async Task RestablecerAsync(ComprasContexto db, CatalogoVisagShop catalogo, IPasswordHasher<Usuario> claves, ModoDemo demo, DateTime ahora)
    {
        await using var transaccion = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("TRUNCATE compras.sesiones, compras.lineas_recepcion, compras.recepciones, compras.lineas_orden, compras.ordenes, compras.proveedores RESTART IDENTITY CASCADE");
        await db.Usuarios.Where(u => !demo.Protegidas.Contains(u.Correo)).ExecuteDeleteAsync();
        await PrepararCuentasAsync(db, claves, ahora);

        var proveedores = Proveedores.Select(p => new Proveedor
        {
            Nombre = p.Nombre,
            Nit = p.Nit,
            Telefono = p.Telefono,
            Correo = p.Correo,
            CreadoEn = ahora.AddDays(-30),
            ActualizadoEn = ahora.AddDays(-30),
        }).ToList();
        db.Proveedores.AddRange(proveedores);
        await db.SaveChangesAsync();

        var muestra = await catalogo.MuestraAsync(6);
        if (muestra.Count > 0)
        {
            var admin = ModoDemo.Administrador.Correo;
            var comprador = ModoDemo.Comprador.Correo;

            var recibida = await NuevaAsync(proveedores[0], [(0, 12), (1, 8)], comprador, ahora.AddDays(-12));
            recibida.Enviar(comprador, ahora.AddDays(-11));
            recibida.Recibir(null, admin, ahora.AddDays(-5));

            var enviada = await NuevaAsync(proveedores[1], [(2, 10), (3, 6)], comprador, ahora.AddDays(-6));
            enviada.Enviar(comprador, ahora.AddDays(-4));

            var cancelada = await NuevaAsync(proveedores[0], [(5, 3)], comprador, ahora.AddDays(-9));
            cancelada.Cancelar(admin, ahora.AddDays(-8));

            await NuevaAsync(proveedores[2], [(4, 5)], comprador, ahora.AddDays(-1));

            var parcial = await NuevaAsync(proveedores[1], [(1, 10), (3, 4)], comprador, ahora.AddDays(-7));
            parcial.Enviar(comprador, ahora.AddDays(-6));
            var primera = parcial.Lineas.OrderBy(l => l.Id).First();
            parcial.Recibir([(primera.Id, Math.Max(1, primera.Cantidad - 4))], admin, ahora.AddDays(-2));
            await db.SaveChangesAsync();
        }

        await transaccion.CommitAsync();

        async Task<Orden> NuevaAsync(Proveedor proveedor, (int Indice, int Cantidad)[] pedido, string usuario, DateTime cuando)
        {
            var entradas = pedido
                .Select(p => (Muestra: muestra[p.Indice % muestra.Count], p.Cantidad))
                .DistinctBy(p => p.Muestra.Base.ProductoId)
                .Select(p => p.Muestra.Base with { Cantidad = p.Cantidad, CostoUnitario = Costo(p.Muestra.Precio) })
                .ToList();
            var (lineas, _) = await catalogo.ArmarLineasAsync(entradas);
            var orden = Orden.Nueva(proveedor.Id, "Orden de ejemplo de la demostración.", lineas, usuario, cuando);
            db.Ordenes.Add(orden);
            await db.SaveChangesAsync();
            return orden;
        }
    }

    private static async Task PrepararCuentasAsync(ComprasContexto db, IPasswordHasher<Usuario> claves, DateTime ahora)
    {
        foreach (var cuenta in ModoDemo.Cuentas)
        {
            var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Correo == cuenta.Correo);
            if (usuario is null)
            {
                usuario = new Usuario { Nombre = cuenta.Nombre, Correo = cuenta.Correo, Rol = cuenta.Rol, CreadoEn = ahora };
                db.Usuarios.Add(usuario);
            }
            usuario.Nombre = cuenta.Nombre;
            usuario.Rol = cuenta.Rol;
            usuario.Activo = true;
            usuario.ActualizadoEn = ahora;
            if (usuario.ClaveHash.Length == 0 || claves.VerifyHashedPassword(usuario, usuario.ClaveHash, ModoDemo.Clave) == PasswordVerificationResult.Failed)
                usuario.ClaveHash = claves.HashPassword(usuario, ModoDemo.Clave);
        }
        await db.Usuarios.Where(u => !u.Activo).ExecuteUpdateAsync(u => u.SetProperty(x => x.Activo, true));
        await db.SaveChangesAsync();
    }

    private static long Costo(long? precio) =>
        precio is { } valor ? Math.Max(100, (long)Math.Round(valor * 0.55 / 100) * 100) : CostoSinPrecio;
}
