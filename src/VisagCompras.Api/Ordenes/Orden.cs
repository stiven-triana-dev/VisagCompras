using System.Text.Json.Serialization;
using VisagCompras.Api.Proveedores;

namespace VisagCompras.Api.Ordenes;

[JsonConverter(typeof(JsonStringEnumConverter<EstadoOrden>))]
public enum EstadoOrden
{
    [JsonStringEnumMemberName("borrador")] Borrador,
    [JsonStringEnumMemberName("enviada")] Enviada,
    [JsonStringEnumMemberName("recibida")] Recibida,
    [JsonStringEnumMemberName("cancelada")] Cancelada,
}

public class ReglaDeNegocioException(string mensaje) : Exception(mensaje);

public class Orden
{
    private readonly List<LineaOrden> lineas = [];

    private Orden() { }

    public int Id { get; private set; }
    public int ProveedorId { get; private set; }
    public Proveedor Proveedor { get; private set; } = null!;
    public EstadoOrden Estado { get; private set; }
    public string? Notas { get; private set; }
    public DateTime CreadaEn { get; private set; }
    public DateTime ActualizadaEn { get; private set; }
    public DateTime? EnviadaEn { get; private set; }
    public DateTime? RecibidaEn { get; private set; }
    public DateTime? CanceladaEn { get; private set; }
    public string CreadaPor { get; private set; } = null!;
    public string? EnviadaPor { get; private set; }
    public string? RecibidaPor { get; private set; }
    public string? CanceladaPor { get; private set; }
    public IReadOnlyList<LineaOrden> Lineas => lineas;

    public string Numero => $"OC-{Id:D4}";
    public int Unidades => lineas.Sum(l => l.Cantidad);
    public long Total => lineas.Sum(l => l.Subtotal);

    public static Orden Nueva(int proveedorId, string? notas, IEnumerable<LineaOrden> lineas, string usuario, DateTime ahora)
    {
        var orden = new Orden
        {
            ProveedorId = proveedorId,
            Estado = EstadoOrden.Borrador,
            Notas = notas,
            CreadaPor = usuario,
            CreadaEn = ahora,
            ActualizadaEn = ahora,
        };
        orden.lineas.AddRange(lineas);
        return orden;
    }

    public void ExigirQueSeaBorrador() => Exigir(EstadoOrden.Borrador, "Solo se puede editar una orden en borrador.");

    public void Editar(string? notas, IEnumerable<LineaOrden> nuevas, DateTime ahora)
    {
        ExigirQueSeaBorrador();
        Notas = notas;
        lineas.Clear();
        lineas.AddRange(nuevas);
        ActualizadaEn = ahora;
    }

    public void CambiarProveedor(int proveedorId, DateTime ahora)
    {
        ExigirQueSeaBorrador();
        ProveedorId = proveedorId;
        ActualizadaEn = ahora;
    }

    public void Enviar(string usuario, DateTime ahora)
    {
        Exigir(EstadoOrden.Borrador, "Solo se puede enviar una orden en borrador.");
        if (lineas.Count == 0) throw new ReglaDeNegocioException("No se puede enviar una orden sin productos.");
        Estado = EstadoOrden.Enviada;
        EnviadaEn = ahora;
        EnviadaPor = usuario;
        ActualizadaEn = ahora;
    }

    public void Recibir(string usuario, DateTime ahora)
    {
        Exigir(EstadoOrden.Enviada, "Solo se puede recibir una orden enviada.");
        Estado = EstadoOrden.Recibida;
        RecibidaEn = ahora;
        RecibidaPor = usuario;
        ActualizadaEn = ahora;
    }

    public void Cancelar(string usuario, DateTime ahora)
    {
        if (Estado == EstadoOrden.Recibida)
            throw new ReglaDeNegocioException("Una orden recibida ya sumó al inventario y no se puede cancelar.");
        if (Estado == EstadoOrden.Cancelada)
            throw new ReglaDeNegocioException("La orden ya está cancelada.");
        Estado = EstadoOrden.Cancelada;
        CanceladaEn = ahora;
        CanceladaPor = usuario;
        ActualizadaEn = ahora;
    }

    private void Exigir(EstadoOrden esperado, string mensaje)
    {
        if (Estado != esperado) throw new ReglaDeNegocioException(mensaje);
    }
}

public class LineaOrden
{
    private LineaOrden() { }

    public LineaOrden(string productoId, string productoNombre, int? tallaId, string tallaNombre, int cantidad, long costoUnitario)
    {
        ProductoId = productoId;
        ProductoNombre = productoNombre;
        TallaId = tallaId;
        TallaNombre = tallaNombre;
        Cantidad = cantidad;
        CostoUnitario = costoUnitario;
    }

    public int Id { get; private set; }
    public int OrdenId { get; private set; }
    public string ProductoId { get; private set; } = null!;
    public string ProductoNombre { get; private set; } = null!;
    public int? TallaId { get; private set; }
    public string TallaNombre { get; private set; } = null!;
    public int Cantidad { get; private set; }
    public long CostoUnitario { get; private set; }

    public long Subtotal => Cantidad * CostoUnitario;
}
