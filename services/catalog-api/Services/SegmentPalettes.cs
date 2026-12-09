namespace Catalog.Api.Services;

/// <summary>Paleta do cardápio (cores aplicadas pelo storefront como variáveis --tenant-*).</summary>
public sealed record SegmentPalette(string Segment, string Name, string CorPrimaria, string CorSecundaria, string CorFundo, string CorTexto);

/// <summary>
/// Cores padrão da loja conforme o segmento. Usadas ao criar a loja e pelo botão
/// "Usar cores do segmento" do painel; o proprietário pode personalizar depois
/// (cores, logo e marca) em Loja → Aparência / Geral.
/// Fonte única: o cadastro e o painel leem daqui via GET /api/v1/segment-palettes.
/// </summary>
public static class SegmentPalettes
{
    public static readonly SegmentPalette Default =
        new("padrao", "Azul clássico", "#1f6feb", "#ffffff", "#f3f4f6", "#2c3e50");

    public static readonly IReadOnlyList<SegmentPalette> All =
    [
        new("lanchonete", "Laranja lanchonete", "#ea580c", "#ffffff", "#fff7ed", "#431407"),
        new("hamburgueria", "Brasa e queijo", "#dc2626", "#ffffff", "#fef3c7", "#1c1917"),
        new("pizzaria", "Forno italiano", "#b91c1c", "#fffdf7", "#fdf6e3", "#3f1d0b"),
        new("marmitaria", "Comida caseira", "#15803d", "#ffffff", "#f0fdf4", "#14532d"),
        new("acai", "Roxo açaí", "#7e22ce", "#ffffff", "#faf5ff", "#3b0764"),
        new("salgaderia", "Dourado salgado", "#b45309", "#ffffff", "#fffbeb", "#451a03"),
        new("confeitaria", "Rosa confeitaria", "#db2777", "#ffffff", "#fdf2f8", "#500724"),
        new("acougue", "Vermelho açougue", "#9f1239", "#ffffff", "#fff1f2", "#4c0519"),
        new("gas", "Azul gás", "#0369a1", "#ffffff", "#f0f9ff", "#082f49"),
        new("japones", "Vermelho sushi", "#be123c", "#ffffff", "#fff1f2", "#4c0519"),
        new("pastelaria", "Amarelo pastel", "#a16207", "#ffffff", "#fefce8", "#422006"),
        new("esfiharia", "Especiarias", "#c2410c", "#ffffff", "#fff7ed", "#431407"),
        new("adega", "Vinho adega", "#7f1d1d", "#ffffff", "#fef2f2", "#450a0a"),
        new("padaria", "Café e trigo", "#78350f", "#ffffff", "#fdf8f3", "#3b1d0a"),
    ];

    /// <summary>Nomes antigos aceitos e convertidos (o Açaí já se chamou "assai").</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["assai"] = "acai",
    };

    /// <summary>
    /// Segmento como é gravado: minúsculo, sem espaços e com nomes antigos convertidos
    /// ("assai" → "acai"). Use em toda entrada de segmento (cadastro, troca pela plataforma, leitura).
    /// </summary>
    public static string Normalize(string? segment)
    {
        var key = (segment ?? "").Trim().ToLowerInvariant();
        return Aliases.TryGetValue(key, out var current) ? current : key;
    }

    public static SegmentPalette For(string? segment)
    {
        var key = Normalize(segment);
        return All.FirstOrDefault(p => p.Segment == key) ?? Default;
    }
}
