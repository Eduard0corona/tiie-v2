using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Tiie.Migracion.Plan;

public static partial class Normalizacion
{
    /// <summary>Clave para agrupar trámites por nombre: sin acentos, en mayúsculas y con espacios simples.</summary>
    public static string ClaveNombre(string nombre)
    {
        ArgumentNullException.ThrowIfNull(nombre);
        var sinAcentos = new StringBuilder(nombre.Length);
        foreach (var c in nombre.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sinAcentos.Append(c);
        return Espacios().Replace(sinAcentos.ToString().Normalize(NormalizationForm.FormC), " ").Trim().ToUpperInvariant();
    }

    /// <summary>Texto con espacios simples, o vacío si no tiene contenido.</summary>
    public static string? Limpiar(string? texto, int? maximo = null)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return null;
        var limpio = Espacios().Replace(texto, " ").Trim();
        return maximo is { } m && limpio.Length > m ? limpio[..m].TrimEnd() : limpio;
    }

    /// <summary>
    /// Texto plano para la versión 2, que muestra los saltos de línea tal cual, o vacío si no tiene contenido.
    /// En 2016 los requisitos y las notas se guardaban en HTML: cada párrafo, título o salto de línea queda en su
    /// propia línea, cada elemento de lista empieza con «- » y una línea en blanco separa una lista del texto que sigue.
    /// Los comentarios y los bloques <c>style</c> y <c>script</c> (lo que deja pegar desde Word o desde una página)
    /// se quitan completos. Un texto sin etiquetas conserva sus líneas y solo se limpian los espacios. En ambos casos
    /// las entidades (<c>&amp;aacute;</c>, <c>&amp;nbsp;</c>) se decodifican.
    /// </summary>
    public static string? TextoDeHtml(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return null;
        var conLineas = texto;
        if (Etiqueta().IsMatch(texto))
        {
            // En HTML los saltos y la sangría del código no se ven: solo las etiquetas de bloque cortan la línea.
            conLineas = BloqueSinTexto().Replace(texto, "");
            conLineas = Espacios().Replace(conLineas, " ");
            conLineas = InicioElementoLista().Replace(conLineas, "\n- ");
            conLineas = FinDeLista().Replace(conLineas, $"\n{MarcaFinDeLista}\n");
            conLineas = LimiteDeBloque().Replace(conLineas, "\n");
            conLineas = Etiqueta().Replace(conLineas, "");
        }
        conLineas = WebUtility.HtmlDecode(conLineas);

        var lineas = new List<string>();
        var trasLista = false;
        foreach (var linea in conLineas.Split('\n'))
        {
            if (linea == MarcaFinDeLista)
            {
                trasLista = lineas.Count > 0;
                continue;
            }
            var limpia = Espacios().Replace(linea.Replace(' ', ' '), " ").Trim();
            if (limpia.Length == 0 || limpia == "-")
                continue;
            if (trasLista && !limpia.StartsWith("- ", StringComparison.Ordinal))
                lineas.Add("");
            trasLista = false;
            lineas.Add(limpia);
        }
        return lineas.Count == 0 ? null : string.Join('\n', lineas);
    }

    // Un carácter de control que no aparece en los textos de 2016 marca dónde cerró una lista.
    private const string MarcaFinDeLista = "\u0001";

    /// <summary>Solo dígitos; vacío si no quedan exactamente <paramref name="digitos"/>.</summary>
    public static string? Digitos(string? texto, int digitos)
    {
        if (texto is null)
            return null;
        var solo = string.Concat(texto.Where(char.IsAsciiDigit));
        return solo.Length == digitos ? solo : null;
    }

    /// <summary>
    /// El valor más frecuente, sin contar vacíos. Un empate lo gana el que aparece primero, así el resultado
    /// no depende del orden en que la base devuelve las filas (el llamador ordena por ID).
    /// </summary>
    public static T? MasComun<T>(IEnumerable<T?> valores)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(valores);
        var conteos = new Dictionary<T, (int Veces, int Primero)>();
        var i = 0;
        foreach (var valor in valores)
        {
            if (valor is not null && !(valor is string s && string.IsNullOrWhiteSpace(s)))
                conteos[valor] = conteos.TryGetValue(valor, out var c) ? (c.Veces + 1, c.Primero) : (1, i);
            i++;
        }
        return conteos.Count == 0 ? null : conteos.OrderByDescending(c => c.Value.Veces).ThenBy(c => c.Value.Primero).First().Key;
    }

    /// <summary><see cref="MasComun{T}(IEnumerable{T})"/> para valores como el costo.</summary>
    public static T? MasComunValor<T>(IEnumerable<T?> valores)
        where T : struct
    {
        ArgumentNullException.ThrowIfNull(valores);
        return MasComun(valores.Select(v => v is { } x ? new Caja<T>(x) : null))?.Valor;
    }

    private sealed record Caja<T>(T Valor);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espacios();

    [GeneratedRegex(@"<[a-zA-Z/!][^>]*>")]
    private static partial Regex Etiqueta();

    // Comentarios (incluidos los condicionales de Office con su XML) y bloques cuyo contenido no es texto visible.
    [GeneratedRegex(@"<!--.*?-->|<(style|script)\b[^>]*>.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex BloqueSinTexto();

    [GeneratedRegex(@"<li\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex InicioElementoLista();

    [GeneratedRegex(@"</(?:ul|ol)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex FinDeLista();

    [GeneratedRegex(@"<br\b[^>]*>|</?(?:p|div|ul|ol|li|h[1-6]|tr|table|blockquote)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LimiteDeBloque();
}
