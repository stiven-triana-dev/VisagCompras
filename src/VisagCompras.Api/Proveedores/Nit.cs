using System.Text.RegularExpressions;

namespace VisagCompras.Api.Proveedores;

public static partial class Nit
{
    private static readonly int[] Pesos = [3, 7, 13, 17, 19, 23, 29, 37, 41, 43, 47, 53, 59, 67, 71];

    [GeneratedRegex(@"^([0-9]{1,3}(\.[0-9]{3})*|[0-9]+)-([0-9])$")]
    private static partial Regex Formato();

    public static int DigitoDeVerificacion(string numero)
    {
        var suma = 0;
        for (var i = 0; i < numero.Length; i++)
        {
            suma += (numero[numero.Length - 1 - i] - '0') * Pesos[i];
        }
        var residuo = suma % 11;
        return residuo < 2 ? residuo : 11 - residuo;
    }

    public static bool TryNormalizar(string? texto, out string nit)
    {
        nit = string.Empty;
        if (string.IsNullOrWhiteSpace(texto)) return false;
        var coincidencia = Formato().Match(texto.Trim().Replace(" ", ""));
        if (!coincidencia.Success) return false;
        var numero = coincidencia.Groups[1].Value.Replace(".", "");
        if (numero.Length is < 6 or > 15) return false;
        var digito = coincidencia.Groups[3].Value[0] - '0';
        if (DigitoDeVerificacion(numero) != digito) return false;
        nit = $"{numero}-{digito}";
        return true;
    }
}
