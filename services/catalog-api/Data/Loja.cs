using System.ComponentModel.DataAnnotations.Schema;

namespace Catalog.Api.Data;

public class Loja
{
    // Sem valor padrão: com Id != 0 o EF envia o valor explicitamente em vez de usar a
    // sequência identity, e novas lojas colidiam com a loja 1 (PK_stores).
    public int Id { get; set; }
    public int TenantId => Id;
    public string Nome { get; set; } = string.Empty;
    [NotMapped]
    public string StoreName { get => Nome; set => Nome = value; }
    public string? Slug { get; set; }
    public string? Cnpj { get; set; }
    [NotMapped]
    public string? CNPJ { get => Cnpj; set => Cnpj = value; }
    public string Telefone { get; set; } = string.Empty;
    [NotMapped]
    public string Whatsapp { get => Telefone; set => Telefone = value; }
    public string? Email { get; set; }
    public string? Endereco { get; set; }
    [NotMapped]
    public string? Address { get => Endereco; set => Endereco = value; }
    public string? Cep { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? LogoUrl { get; set; }
    public string? BannerUrl { get; set; }
    public string? CoverUrl { get; set; }
    public string CorPrimaria { get; set; } = "#1f6feb";
    public string CorSecundaria { get; set; } = "#ffffff";
    public string CorFundo { get; set; } = "#f3f4f6";
    public string CorTexto { get; set; } = "#2c3e50";
    public string TipoCard { get; set; } = "foto-grande";
    public string LayoutCardapio { get; set; } = "grade";
    public string EstiloBotao { get; set; } = "arredondado";
    public bool IsTeste { get; set; }
    /// <summary>Modelo personalizado da mensagem de WhatsApp do pedido; null = modelo padrão.</summary>
    public string? WhatsAppOrderTemplate { get; set; }
    // ── Destaque no topo do cardápio (painel → Loja → Aparência) ──
    public bool HeroEnabled { get; set; }
    /// <summary>Produto carro-chefe exibido no destaque; null = sem produto.</summary>
    public string? HeroProductId { get; set; }
    public string? HeroTitle { get; set; }
    public string? HeroSubtitle { get; set; }
    /// <summary>Exibição dos produtos no cardápio: "vertical" (todas as categorias numa rolagem) ou
    /// "horizontal" (carrossel por categoria, como a Fabin). Nulo = padrão (Fabin horizontal; demais vertical).</summary>
    public string? MenuLayout { get; set; }
    /// <summary>Encomendas: horário de corte "HH:mm" (depois dele o prazo em dias conta a partir de amanhã).
    /// Null = padrão 18:00; "" (gravado como "-") = sem corte.</summary>
    public string? OrderCutoff { get; set; }
    /// <summary>Encomendas: antecedência máxima em dias (null = 30).</summary>
    public int? MaxAdvanceDays { get; set; }
    /// <summary>Encomendas: false ou nulo = pausadas (produtos sob encomenda ficam indisponíveis). O painel
    /// só oferece a opção no segmento confeitaria.</summary>
    public bool? AcceptScheduledOrders { get; set; }
    /// <summary>"Mais Vendidos": vendas mínimas em 30 dias (null = 10; 0 = categoria desligada).</summary>
    public int? BestSellersMinSales { get; set; }
    /// <summary>Cores/card salvos pelo painel. A Fabin mantém o visual original do cardápio enquanto for false.</summary>
    public bool ThemeCustomized { get; set; }
    public DateTime DataCriacao { get; set; } = DateTime.UtcNow;
    public DateTime DataAtualizacao { get; set; } = DateTime.UtcNow;
    public string PixKey { get; set; } = string.Empty;
    public string PixKeyLabel { get; set; } = "Telefone";
    public decimal MinOrder { get; set; }
    public string CurrencyLocale { get; set; } = "pt-BR";
    public string ScheduleJson { get; set; } = "{}";
    public string DeliveryFeesJson { get; set; } = "{}";
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public decimal DeliveryFeePerKm { get; set; }
    public decimal MaxDeliveryKm { get; set; }
    public decimal MinDeliveryFee { get; set; }
    public int AverageDeliveryMinutes { get; set; } = 40;
    public string? BreadOptionsJson { get; set; }
    public bool AcceptingOrders { get; set; } = true;
    public string? AddressNumber { get; set; }
    public string? IconUrl { get; set; }
    public DateTime? ExtendedCloseUntilUtc { get; set; }
    public bool AutoAdvancePreparing { get; set; }
    public int AutoAdvancePreparingMinutes { get; set; } = 5;
    public bool DineInEnabled { get; set; }
    public bool CustomerQrOrdersEnabled { get; set; }
    public bool WaiterOrdersEnabled { get; set; }
    public bool AllowManualTableEntry { get; set; }
    public bool RequireCustomerNameForQrOrder { get; set; }
    public bool AllowCustomerChooseWaiter { get; set; }
    public int? TableCount { get; set; }
    public int WaiterSessionHours { get; set; } = 8;
}
