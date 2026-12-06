using System.Text.Json.Serialization;
using VisagCompras.Api.Proveedores;

namespace VisagCompras.Api.Ordenes;

[JsonConverter(typeof(JsonStringEnumConverter<EstadoOrden>))]
public enum EstadoOrden
{
    [JsonStringEnumMemberName("borrador")] Borrador,
    [JsonStringEnumMemberName("enviada")] Enviada,
    [JsonStringEnumMemberName("parcial")] Parcial,
    [JsonStringEnumMemberName("recibida")] Recibida,
    [JsonStringEnumMemberName("cancelada")] Cancelada,
}

public class ReglaDeNegocioException(string mensaje) : Exception(mensaje);

public class Orden
{
    private readonly List<LineaOrden> lineas = [];
    private readonly List<Recepcion> recepciones = [];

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
    public IReadOnlyList<Recepcion> Recepciones => recepciones;

    public string Numero => $"OC-{Id:D4}";
    public int Unidades => lineas.Sum(l => l.Cantidad);
    public long Total => lineas.Sum(l => l.Subtotal);
    public int UnidadesRecibidas => lineas.Sum(l => l.CantidadRecibida);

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

    public Recepcion Recibir(IReadOnlyCollection<(int LineaId, int Cantidad)>? cantidades, string usuario, DateTime ahora)
    {
        if (Estado != EstadoOrden.Enviada && Estado != EstadoOrden.Parcial)
            throw new ReglaDeNegocioException("Solo se puede recibir una orden enviada o recibida en parte.");

        List<(LineaOrden Linea, int Cantidad)> pedido = cantidades is null
            ? lineas.Where(l => l.Pendiente > 0).OrderBy(l => l.Id).Select(l => (Linea: l, Cantidad: l.Pendiente)).ToList()
            : [.. cantidades.Select(c => (Linea: LineaDeEstaOrden(c.LineaId), c.Cantidad))];

        var repetida = cantidades?.GroupBy(c => c.LineaId).FirstOrDefault(g => g.Count() > 1);
        if (repetida is not null)
            throw new ReglaDeNegocioException($"La línea {repetida.Key} aparece más de una vez en la entrega.");

        foreach (var (linea, cantidad) in pedido)
        {
            if (cantidad < 1)
                throw new ReglaDeNegocioException($"La cantidad de {linea.Descripcion} debe ser al menos 1.");
            if (cantidad > linea.Pendiente)
                throw new ReglaDeNegocioException(linea.Pendiente == 0
                    ? $"{linea.Descripcion} ya llegó completo."
                    : $"De {linea.Descripcion} faltan {linea.Pendiente} unidades; no se pueden recibir {cantidad}.");
        }

        var recepcion = new Recepcion(recepciones.Count + 1, usuario, ahora);
        foreach (var (linea, cantidad) in pedido)
        {
            linea.SumarRecibidas(cantidad);
            recepcion.Agregar(linea, cantidad);
        }
        recepciones.Add(recepcion);

        if (lineas.All(l => l.Pendiente == 0))
        {
            Estado = EstadoOrden.Recibida;
            RecibidaEn = ahora;
            RecibidaPor = usuario;
        }
        else
        {
            Estado = EstadoOrden.Parcial;
        }
        ActualizadaEn = ahora;
        return recepcion;
    }

    private LineaOrden LineaDeEstaOrden(int lineaId) =>
        lineas.FirstOrDefault(l => l.Id == lineaId)
        ?? throw new ReglaDeNegocioException($"La línea {lineaId} no pertenece a la orden {Numero}.");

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

    public int CantidadRecibida { get; private set; }

    public long Subtotal => Cantidad * CostoUnitario;
    public int Pendiente => Cantidad - CantidadRecibida;
    public string Descripcion => TallaId is null ? ProductoNombre : $"{ProductoNombre} talla {TallaNombre}";

    internal void SumarRecibidas(int cantidad) => CantidadRecibida += cantidad;
}

public class Recepcion
{
    private readonly List<LineaRecepcion> lineas = [];

    private Recepcion() { }

    internal Recepcion(int numero, string usuario, DateTime ahora)
    {
        Numero = numero;
        RecibidaPor = usuario;
        RecibidaEn = ahora;
    }

    public int Id { get; private set; }
    public int OrdenId { get; private set; }
    public int Numero { get; private set; }
    public DateTime RecibidaEn { get; private set; }
    public string RecibidaPor { get; private set; } = null!;
    public IReadOnlyList<LineaRecepcion> Lineas => lineas;

    public int Unidades => lineas.Sum(l => l.Cantidad);

    internal void Agregar(LineaOrden linea, int cantidad) => lineas.Add(new LineaRecepcion(linea, cantidad));
}

public class LineaRecepcion
{
    private LineaRecepcion() { }

    internal LineaRecepcion(LineaOrden linea, int cantidad)
    {
        Linea = linea;
        Cantidad = cantidad;
    }

    public int Id { get; private set; }
    public int RecepcionId { get; private set; }
    public int LineaOrdenId { get; private set; }
    public LineaOrden Linea { get; private set; } = null!;
    public int Cantidad { get; private set; }
}
