using Catalog.Api.Data;

namespace Catalog.Api.Services;

/// <summary>Produto de exemplo criado com a loja (foto em Assets/sample-products).</summary>
public sealed record SampleProduct(string Name, string Description, decimal Price, int CategoryIndex, string PhotoFile);

/// <summary>Cardápio inicial por segmento: categorias + dois produtos com foto real.</summary>
public sealed record SampleMenu(IReadOnlyList<string> Categories, IReadOnlyList<SampleProduct> Products);

/// <summary>
/// Cardápio de exemplo do cadastro de lojas. As fotos são do Unsplash (licença Unsplash,
/// uso comercial gratuito; créditos em Assets/sample-products/CREDITOS.md) e são copiadas
/// para os uploads da loja — o lojista edita ou remove como qualquer outro produto.
/// </summary>
public static class SampleCatalog
{
    /// <summary>Prefixo do arquivo das fotos de exemplo (o checklist do painel o reconhece).</summary>
    public const string PhotoPrefix = "exemplo-";

    public static string AssetsDirectory =>
        Path.Combine(AppContext.BaseDirectory, "Assets", "sample-products");

    private static readonly Dictionary<string, SampleMenu> Menus = new(StringComparer.Ordinal)
    {
        ["lanchonete"] = new(
            ["Lanches", "Porções", "Bebidas"],
            [
                new("X-Bacon Salada", "Pão com gergelim, hambúrguer, queijo, bacon, alface, tomate e cebola.", 25.00m, 0, "lanchonete-1.jpg"),
                new("Batata Frita", "Porção de batata frita crocante. Acompanha ketchup.", 19.00m, 1, "lanchonete-2.jpg"),
            ]),
        ["hamburgueria"] = new(
            ["Hambúrgueres", "Acompanhamentos", "Bebidas"],
            [
                new("Smash Duplo Cheddar", "Dois smash burgers, cheddar cremoso, picles e molho da casa no pão brioche.", 33.00m, 0, "hamburgueria-1.jpg"),
                new("Burger da Casa", "Blend artesanal duplo, queijo, alface, tomate, cebola, picles e molho especial.", 30.00m, 0, "hamburgueria-2.jpg"),
            ]),
        // A categoria "Pizzas" nasce permitindo meio a meio (HalfHalfByDefault).
        ["pizzaria"] = new(
            ["Pizzas", "Bebidas"],
            [
                new("Pizza Margherita", "Molho de tomate, muçarela e manjericão fresco.", 55.00m, 0, "pizzaria-1.jpg"),
                new("Pizza de Rúcula", "Muçarela, rúcula, tomate, azeitonas pretas e presunto cru.", 60.00m, 0, "pizzaria-2.jpg"),
            ]),
        ["marmitaria"] = new(
            ["Marmitas", "Bebidas"],
            [
                new("Marmita de Frango Grelhado", "Arroz, feijão, frango grelhado, milho e salada.", 23.00m, 0, "marmitaria-1.jpg"),
                new("Marmita de Bife Grelhado", "Arroz, bife grelhado ao molho e legumes salteados.", 27.00m, 0, "marmitaria-2.jpg"),
            ]),
        ["acai"] = new(
            ["Açaí", "Bebidas"],
            [
                new("Açaí Tradicional 500 ml", "Açaí com banana, morango, framboesa, mirtilo, granola e chia.", 23.00m, 0, "acai-1.jpg"),
                new("Açaí Frutas Vermelhas 700 ml", "Açaí com morango, framboesa, amora, mirtilo, banana, granola e pasta de amendoim.", 30.00m, 0, "acai-2.jpg"),
            ]),
        ["salgaderia"] = new(
            ["Salgados fritos", "Salgados assados", "Bebidas"],
            [
                new("Cento de Salgados Fritos", "Coxinha, bolinha de queijo, risole e quibe. 100 unidades, sai quentinho.", 89.00m, 0, "salgaderia-1.jpg"),
                new("Pastel de Carne", "Massa crocante recheada com carne moída temperada.", 9.00m, 0, "salgaderia-2.jpg"),
            ]),
        ["confeitaria"] = new(
            ["Bolos", "Doces", "Tortas"],
            [
                new("Fatia de Bolo de Chocolate", "Massa de chocolate, recheio cremoso e cobertura com cookies.", 14.00m, 0, "confeitaria-1.jpg"),
                new("Folhado de Maçã", "Massa folhada com lâminas de maçã em forma de rosa e açúcar de confeiteiro.", 9.50m, 1, "confeitaria-2.jpg"),
            ]),
        ["acougue"] = new(
            ["Bovinos", "Suínos", "Aves", "Linguiças"],
            [
                new("Contra-filé (kg)", "Peça limpa, cortada em bifes na espessura que você preferir. Preço por quilo.", 55.00m, 0, "acougue-1.jpg"),
                new("Bisteca Suína (kg)", "Bisteca fresca, ideal para grelhar ou fritar. Preço por quilo.", 28.00m, 1, "acougue-2.jpg"),
            ]),
        ["gas"] = new(
            ["Gás de cozinha", "Água"],
            [
                new("Botijão de Gás P13", "Gás de cozinha 13 kg com entrega e instalação. Troca do vasilhame vazio.", 120.00m, 0, "gas-1.jpg"),
                new("Água Mineral 5 L", "Garrafão de água mineral de 5 litros.", 12.00m, 1, "gas-2.jpg"),
            ]),
        ["japones"] = new(
            ["Combinados", "Temakis", "Pratos quentes", "Bebidas"],
            [
                new("Combinado 20 Peças", "Sushis, uramakis, hossomakis e sashimis de salmão. Acompanha shoyu e gengibre.", 69.00m, 0, "japones-1.jpg"),
                new("Temaki de Salmão", "Cone de alga com arroz, salmão fresco em cubos e cebolinha.", 32.00m, 1, "japones-2.jpg"),
            ]),
        ["pastelaria"] = new(
            ["Pastéis salgados", "Pastéis doces", "Bebidas"],
            [
                new("Pastel de Carne", "Massa crocante recheada com carne moída temperada.", 12.00m, 0, "pastelaria-1.jpg"),
                new("Pastel de Queijo", "Massa crocante recheada com muçarela derretida.", 11.00m, 0, "pastelaria-2.jpg"),
            ]),
        ["esfiharia"] = new(
            ["Esfihas abertas", "Esfihas fechadas", "Pratos árabes", "Bebidas"],
            [
                new("Esfiha de Carne", "Massa macia aberta com carne temperada, tomate, cebola e limão.", 6.50m, 0, "esfiharia-1.jpg"),
                new("Kibe Frito", "Kibe de carne com trigo, hortelã e especiarias. Unidade.", 7.00m, 2, "esfiharia-2.jpg"),
            ]),
        // Bebida alcoólica: o aviso de venda para maiores vem na descrição (o lojista pode editar).
        ["adega"] = new(
            ["Cervejas", "Destilados", "Vinhos", "Sem álcool", "Gelo e carvão"],
            [
                new("Cerveja Lata 350 ml (pack com 12)", "Cerveja pilsen gelada, pack com 12 latas. Venda proibida para menores de 18 anos.", 48.00m, 0, "adega-1.jpg"),
                new("Gelo em Cubos 5 kg", "Saco de gelo em cubos de 5 kg para a festa ou o churrasco.", 15.00m, 4, "adega-2.jpg"),
            ]),
        ["padaria"] = new(
            ["Pães", "Lanches", "Doces", "Bebidas"],
            [
                new("Pão Francês (kg)", "Pão francês fresquinho, saindo do forno o dia todo. Preço por quilo.", 18.00m, 0, "padaria-1.jpg"),
                new("Pão de Queijo (6 unidades)", "Pão de queijo mineiro, crocante por fora e macio por dentro.", 12.00m, 1, "padaria-2.jpg"),
            ]),
    };

    private static readonly SampleMenu Fallback = Menus["lanchonete"];

    /// <summary>Títulos de categoria criados pelos cardápios de exemplo (inclui o modelo antigo).</summary>
    public static readonly HashSet<string> SampleCategoryTitles = new(
        Menus.Values.SelectMany(m => m.Categories).Concat(["Lanches", "Bebidas", "Porções"]),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Produto criado pelo cadastro: foto com prefixo exemplo- ou o antigo "Produto de exemplo".</summary>
    public static bool IsSampleProduct(string? name, string? imageUrl) =>
        (imageUrl ?? "").Contains("/products/" + PhotoPrefix, StringComparison.OrdinalIgnoreCase)
        || string.Equals((name ?? "").Trim(), "Produto de exemplo", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Cria os produtos de exemplo do cardápio nas categorias indicadas (mesma ordem de menu.Categories),
    /// copiando as fotos para uploads/stores/{slug}/products. Arquivos gravados entram em createdFiles (rollback).
    /// Foto ausente/corrompida não impede: o produto fica sem foto.
    /// </summary>
    public static async Task<List<ProductEntity>> CreateProductsAsync(
        SampleMenu menu,
        IReadOnlyList<CategoryEntity> categories,
        int storeId,
        string slug,
        string uploadsRoot,
        List<string> createdFiles,
        int firstSortOrder,
        CancellationToken ct)
    {
        var products = new List<ProductEntity>();
        var sortOrder = firstSortOrder;
        foreach (var item in menu.Products)
        {
            products.Add(new ProductEntity
            {
                Id = Guid.NewGuid().ToString("N"),
                StoreId = storeId,
                CategoryId = categories[Math.Clamp(item.CategoryIndex, 0, categories.Count - 1)].Id,
                Name = item.Name,
                Description = item.Description,
                Price = item.Price,
                ImageUrl = await SavePhotoAsync(item, slug, uploadsRoot, createdFiles, ct),
                Available = true,
                ShowInMenu = true,
                SortOrder = sortOrder++
            });
        }
        return products;
    }

    private static async Task<string?> SavePhotoAsync(SampleProduct item, string slug, string uploadsRoot, List<string> createdFiles, CancellationToken ct)
    {
        var path = Path.Combine(AssetsDirectory, item.PhotoFile);
        if (!File.Exists(path)) return null;
        try
        {
            await using var stream = File.OpenRead(path);
            // Pasta da loja (uploads/stores/{slug}/products): sai junto quando a loja é removida.
            var url = await ImageStorage.SaveProductPhotoAsync(stream, uploadsRoot, $"{PhotoPrefix}{slug}-{item.Name}", ct,
                folder: StoreUploads.ProductsFolder(slug));
            createdFiles.Add(url);
            return url;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static SampleMenu For(string? segment) =>
        Menus.TryGetValue(SegmentPalettes.Normalize(segment), out var menu) ? menu : Fallback;

    /// <summary>Categoria de exemplo que nasce permitindo pizza meio a meio (pizzarias: "Pizzas").</summary>
    public static bool HalfHalfByDefault(string? segment, string? title) =>
        SegmentPalettes.Normalize(segment) == "pizzaria" && (title?.Trim().StartsWith("Pizza", StringComparison.OrdinalIgnoreCase) ?? false);
}
