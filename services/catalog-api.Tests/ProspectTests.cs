using System.Net;
using System.Text;
using Catalog.Api.Platform;
using Catalog.Api.Platform.Prospects;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Catalog.Api.Tests;

/// <summary>Prospecção: regras puras, busca gratuita no OpenStreetMap (HTTP falso) e modo sem banco.</summary>
public class ProspectTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("(19) 99999-8888", "5519999998888")]
    [InlineData("+55 19 99999-8888", "5519999998888")]
    [InlineData("019 99999-8888", "5519999998888")]
    [InlineData("(19) 3333-4444", null)] // fixo
    [InlineData("99999-8888", null)]     // sem DDD
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NormalizeWhatsApp_accepts_only_brazilian_mobiles(string? phone, string? expected) =>
        Assert.Equal(expected, ProspectRules.NormalizeWhatsApp(phone));

    [Fact]
    public void Score_favors_priority_segment_volume_rating_mobile_and_no_own_site()
    {
        var best = ProspectRules.Score("pizzaria", 4.6, 230, "(19) 99999-8888", "https://www.ifood.com.br/delivery/x");
        Assert.Equal(100, best);

        var weak = ProspectRules.Score(null, 3.2, 4, "(19) 3333-4444", "https://pizzariaexemplo.com.br");
        Assert.Equal(0, weak);

        Assert.True(ProspectRules.Score("pizzaria", 4.6, 230, null, null) > ProspectRules.Score("gas", 4.6, 230, null, null));
    }

    [Fact]
    public void Touch_follows_cadence_D0_D2_D5_D10_then_stops()
    {
        var first = ProspectRules.Touch(ProspectRules.New, 0, Now)!;
        Assert.Equal(ProspectRules.Contacted, first.Status);
        Assert.Equal(Now.AddDays(2), first.NextActionAt);

        Assert.Equal(Now.AddDays(3), ProspectRules.Touch(ProspectRules.Contacted, 1, Now)!.NextActionAt);
        Assert.Equal(Now.AddDays(5), ProspectRules.Touch(ProspectRules.Contacted, 2, Now)!.NextActionAt);

        // Depois do 4º toque: decidir em 3 dias (sem resposta → perdido); um 5º toque não agenda mais nada.
        var last = ProspectRules.Touch(ProspectRules.Contacted, 3, Now)!;
        Assert.Equal(4, last.Touches);
        Assert.Equal(Now.AddDays(3), last.NextActionAt);
        Assert.Null(ProspectRules.Touch(ProspectRules.Contacted, 4, Now)!.NextActionAt);
    }

    [Fact]
    public void Touch_on_scheduled_call_reminds_next_day()
    {
        var t = ProspectRules.Touch(ProspectRules.Scheduled, 3, Now)!;
        Assert.Equal(ProspectRules.Scheduled, t.Status);
        Assert.Equal(Now.AddDays(1), t.NextActionAt);
    }

    [Fact]
    public void PastContact_puts_self_found_lead_in_the_cadence_from_the_last_contact()
    {
        var threeDaysAgo = Now.AddDays(-3);
        var one = ProspectRules.PastContact(ProspectRules.New, 1, threeDaysAgo, null, keepCurrent: false);
        Assert.Equal(ProspectRules.Contacted, one.Status);
        Assert.Equal(1, one.Touches);
        Assert.Equal(threeDaysAgo.AddDays(2), one.NextActionAt); // já vencido: entra na fila de hoje

        var chosen = Now.AddDays(5);
        Assert.Equal(chosen, ProspectRules.PastContact(ProspectRules.New, 2, threeDaysAgo, chosen, keepCurrent: true).NextActionAt);

        // Quem já respondeu continua respondido, com a próxima ação que tinha.
        var replied = ProspectRules.PastContact(ProspectRules.Replied, 9, threeDaysAgo, Now.AddDays(1), keepCurrent: false);
        Assert.Equal(ProspectRules.Replied, replied.Status);
        Assert.Equal(ProspectRules.MaxTouches, replied.Touches);
        Assert.Equal(Now.AddDays(1), replied.NextActionAt);
    }

    private static UpsertProspectRequest Req(string? status = null, int? touches = null) =>
        new(null, null, null, null, null, null, null, null, null, status, null, null, null, null, null, null, Touches: touches);

    [Fact]
    public void ChangeEvents_records_past_contact_and_status_change_with_reason()
    {
        var e = new Catalog.Api.Data.ProspectEntity { Status = ProspectRules.New };
        var before = ProspectService.Snapshot.Of(e);
        e.Status = ProspectRules.Contacted;
        e.Touches = 2;
        e.LastContactAt = Now.AddDays(-4);
        e.LastChannel = "presencial";
        var events = ProspectService.ChangeEvents(before, e, Req(touches: 2), Now);
        Assert.Equal(2, events.Count);
        Assert.Equal(ProspectRules.HistoryPast, events[0].Kind);
        Assert.Equal(Now.AddDays(-4), events[0].At);
        Assert.Equal("presencial", events[0].Channel);
        Assert.Equal(2, events[0].Step);
        Assert.Equal(ProspectRules.HistoryStatus, events[1].Kind);
        Assert.Equal((ProspectRules.New, ProspectRules.Contacted), (events[1].FromStatus, events[1].ToStatus));

        // Perdido com retomada: motivo e data na nota.
        var lost = new Catalog.Api.Data.ProspectEntity { Status = ProspectRules.Contacted, Touches = 4 };
        var b2 = ProspectService.Snapshot.Of(lost);
        lost.Status = ProspectRules.Lost;
        lost.LostReason = "Sem tempo agora";
        lost.NextActionAt = new DateTime(2027, 1, 6, 15, 0, 0, DateTimeKind.Utc);
        var ev = Assert.Single(ProspectService.ChangeEvents(b2, lost, Req(ProspectRules.Lost), Now));
        Assert.Equal("Sem tempo agora · retomar em 06/01/2027", ev.Note);

        // Chamada marcada: horário de São Paulo.
        var call = new Catalog.Api.Data.ProspectEntity { Status = ProspectRules.Replied };
        var b3 = ProspectService.Snapshot.Of(call);
        call.Status = ProspectRules.Scheduled;
        call.NextActionAt = new DateTime(2026, 12, 8, 13, 0, 0, DateTimeKind.Utc);
        Assert.Equal("Chamada em 08/12 10:00", Assert.Single(ProspectService.ChangeEvents(b3, call, Req(ProspectRules.Scheduled), Now)).Note);

        // Edição sem mudança de situação nem de contato: nada no histórico.
        Assert.Empty(ProspectService.ChangeEvents(ProspectService.Snapshot.Of(call), call, Req(), Now));
    }

    [Theory]
    [InlineData("Açaí da Praça", "Ribeirão Preto", null, null, "acai  da praca", "ribeirao preto", null, null, "mesmo nome e cidade")]
    [InlineData("Açaí da Praça", "", null, null, "Acai da Praca", "Franca", null, null, "mesmo nome e cidade")] // cidade vazia em um
    [InlineData("Açaí da Praça", "Ribeirão Preto", null, null, "Açaí da Praça", "Franca", null, null, null)]   // homônimo em outra cidade
    [InlineData("Loja A", null, "5519999998888", null, "Loja B", null, "5519999998888", null, "mesmo WhatsApp")]
    [InlineData("Loja A", null, null, "lojaa", "Outra", null, null, "LojaA", "mesmo Instagram")]
    [InlineData("Loja A", null, null, null, "Loja B", null, null, null, null)]
    public void DuplicateReason_matches_whatsapp_instagram_or_name_in_same_city(
        string name, string? city, string? wa, string? ig, string otherName, string? otherCity, string? otherWa, string? otherIg, string? expected) =>
        Assert.Equal(expected, ProspectRules.DuplicateReason(name, city, wa, ig, otherName, otherCity, otherWa, otherIg));

    [Theory]
    [InlineData("Instagram ", "instagram")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("tiktok", null)]
    public void CleanOption_accepts_only_known_channels(string? value, string? expected) =>
        Assert.Equal(expected, ProspectRules.CleanOption(value, ProspectRules.Channels));

    [Theory]
    [InlineData("Economia", "economia")]
    [InlineData("tempo", "tempo")]
    [InlineData(null, "")]
    [InlineData("desconto", null)]
    public void CleanOption_accepts_only_known_message_angles(string? value, string? expected) =>
        Assert.Equal(expected, ProspectRules.CleanOption(value, ProspectRules.MessageAngles));

    [Fact]
    public void Touch_is_refused_for_do_not_contact_and_follows_up_replies()
    {
        Assert.Null(ProspectRules.Touch(ProspectRules.DoNotContact, 2, Now));
        var replied = ProspectRules.Touch(ProspectRules.Replied, 2, Now)!;
        Assert.Equal(ProspectRules.Replied, replied.Status);
        Assert.Equal(Now.AddDays(2), replied.NextActionAt);
    }

    [Fact]
    public void NextActionForStatus_clears_on_closed_statuses()
    {
        Assert.Null(ProspectRules.NextActionForStatus(ProspectRules.Lost, null, Now));
        Assert.Equal(Now.AddDays(90), ProspectRules.NextActionForStatus(ProspectRules.Lost, Now.AddDays(90), Now)); // retomada
        Assert.Null(ProspectRules.NextActionForStatus(ProspectRules.DoNotContact, Now, Now));
        Assert.Equal(Now.AddDays(1), ProspectRules.NextActionForStatus(ProspectRules.Scheduled, null, Now));
        Assert.Equal(Now.AddDays(90), ProspectRules.NextActionForStatus(ProspectRules.OtherSystem, Now.AddDays(90), Now));
        Assert.Null(ProspectRules.NextActionForStatus(ProspectRules.OtherSystem, null, Now));
        Assert.True(ProspectRules.IsValidStatus(ProspectRules.OtherSystem));
        // Retomada de quem usa outro sistema: conta o toque e sai da fila, sem voltar à cadência.
        var t = ProspectRules.Touch(ProspectRules.OtherSystem, 4, Now)!;
        Assert.Equal((ProspectRules.OtherSystem, 5, (DateTime?)null), (t.Status, t.Touches, t.NextActionAt));
        Assert.Equal(Now.AddDays(1), ProspectRules.NextActionForStatus(ProspectRules.Replied, null, Now));
    }

    [Fact]
    public void Campaign_roundtrips_and_survives_signup_token_normalization()
    {
        var id = Guid.NewGuid();
        var campaign = ProspectRules.CampaignFor(id);
        Assert.Equal(campaign, Catalog.Api.Services.SignupAttribution.Token(campaign));
        Assert.Equal(id, ProspectRules.ProspectIdFromCampaign(campaign));
        Assert.Null(ProspectRules.ProspectIdFromCampaign("black-friday"));
    }

    [Theory]
    [InlineData("  Anota   AI ", "Anota AI")]
    [InlineData("Sistema\nnovo", "Sistemanovo")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void CleanDigitalMenuName(string? input, string? expected) =>
        Assert.Equal(expected, ProspectRules.CleanDigitalMenuName(input));

    [Fact]
    public void CleanDigitalMenuName_caps_at_60_characters() =>
        Assert.Equal(60, ProspectRules.CleanDigitalMenuName(new string('x', 80))!.Length);

    [Theory]
    [InlineData("@Loja.Exemplo", "loja.exemplo")]
    [InlineData("https://www.instagram.com/loja_exemplo/?hl=pt", "loja_exemplo")]
    [InlineData("loja exemplo", null)]
    public void NormalizeInstagram(string input, string? expected) =>
        Assert.Equal(expected, ProspectRules.NormalizeInstagram(input));

    [Fact]
    public void BuildQuery_uses_segment_term_and_requires_city()
    {
        Assert.Equal("açaí em Campinas SP", ProspectService.BuildQuery(null, "Campinas SP", "acai"));
        Assert.Equal("pizza em Sorocaba", ProspectService.BuildQuery("pizza", "Sorocaba", null));
        Assert.Equal("comida em Sorocaba", ProspectService.BuildQuery(null, "Sorocaba", null));
        Assert.Null(ProspectService.BuildQuery("pizza", "", null));
        Assert.Equal("acai", ProspectService.NormalizeSegment("assai"));
        Assert.Equal("padaria", ProspectService.NormalizeSegment("padaria"));
        Assert.Null(ProspectService.NormalizeSegment("floricultura"));
    }

    [Theory]
    [InlineData("Ribeirão Preto SP", "Ribeirão Preto", "SP")]
    [InlineData("Ribeirão Preto - sp", "Ribeirão Preto", "SP")]
    [InlineData("Ribeirão Preto/SP", "Ribeirão Preto", "SP")]
    [InlineData("Ribeirão Preto", "Ribeirão Preto", null)]
    [InlineData("Campo Grande MS", "Campo Grande", "MS")]
    public void ParseCity_splits_city_and_uf(string input, string city, string? uf)
    {
        var (c, s) = OsmPlacesClient.ParseCity(input, null);
        Assert.Equal(city, c);
        Assert.Equal(uf, s);
    }

    [Fact]
    public void Overpass_query_is_accent_insensitive_and_strips_unsafe_characters()
    {
        var q = OsmPlacesClient.BuildSearchQuery(new PlaceSearchRequest("Ribeirao Preto\"];out;", "SP", "pizzaria", null))!;
        Assert.Contains("BR-SP", q);
        Assert.Contains("r[iíìîïIÍÌÎÏ]b", q);
        Assert.Contains("pizz", q);
        Assert.DoesNotContain("\\", q);
        Assert.Equal(2, q.Split("\"name\"~\"^").Length); // só a cidade: o texto injetado não abre outro filtro
        Assert.Null(OsmPlacesClient.BuildSearchQuery(new PlaceSearchRequest(" ", null, null, null)));
    }

    [Theory]
    [InlineData("Pizzaria do Zé", null, "restaurant", null, "pizzaria")]
    [InlineData("Chef Nômade", "burger", "restaurant", null, "hamburgueria")]
    [InlineData("Senhor Açaí", null, "fast_food", null, "acai")]
    [InlineData("Água Doce Cachaçaria", null, "restaurant", null, null)]
    [InlineData("Casa de Carnes", null, null, "butcher", "acougue")]
    [InlineData("Zéu-Zéu Lanches", null, "fast_food", null, "lanchonete")]
    [InlineData("Sushi Kento", null, "restaurant", null, "japones")]
    [InlineData("Casa Oriental", "japanese", "restaurant", null, "japones")]
    [InlineData("Pastelaria da Feira", null, "fast_food", null, "pastelaria")]
    [InlineData("Esfiharia Beirute", null, "fast_food", null, "esfiharia")]
    [InlineData("Restaurante Cedro", "lebanese", "restaurant", null, "esfiharia")]
    [InlineData("Coxinha da Vila", null, "fast_food", null, "salgaderia")]
    [InlineData("Adega do Bairro", null, null, null, "adega")]
    [InlineData("Empório", null, null, "alcohol", "adega")]
    [InlineData("Padaria e Confeitaria Pão Nosso", null, null, "bakery", "padaria")]
    [InlineData("Pão Dourado", null, null, "bakery", "padaria")]
    [InlineData("Doces da Vó", null, null, "confectionery", "confeitaria")]
    public void GuessSegment(string name, string? cuisine, string? amenity, string? shop, string? expected) =>
        Assert.Equal(expected, OsmPlacesClient.GuessSegment(name, cuisine, amenity, shop));

    [Fact]
    public async Task Osm_search_maps_skips_chains_falls_back_to_next_server_and_caches()
    {
        var calls = new List<string>();
        var client = Osm(req =>
        {
            calls.Add(req.RequestUri!.Host);
            if (req.RequestUri.Host == "one.test") return new HttpResponseMessage(HttpStatusCode.GatewayTimeout);
            Assert.Contains("WaDelivery", req.Headers.UserAgent.ToString());
            return Json("""
                {"elements":[
                 {"type":"node","id":1,"tags":{"name":"Pizzaria Boa","amenity":"restaurant","cuisine":"pizza","phone":"+55 16 99999-8888;+55 16 3333-4444","contact:instagram":"https://instagram.com/pizzariaboa","addr:street":"Rua A","addr:housenumber":"10","opening_hours":"Mo-Su 18:00-23:00"}},
                 {"type":"way","id":2,"center":{"lat":-21.1,"lon":-47.8},"tags":{"name":"McDonald's","brand":"McDonald's","amenity":"fast_food"}},
                 {"type":"node","id":3,"tags":{"amenity":"restaurant"}}
                ]}
                """);
        }, maxPerDay: 5);

        var result = await client.SearchAsync(new PlaceSearchRequest("Ribeirão Preto", "SP", "pizzaria", null), default);
        var place = Assert.Single(result.Places);
        Assert.Equal("osm:node/1", place.PlaceId);
        Assert.Equal("+55 16 99999-8888", place.Phone);
        Assert.Equal("pizzariaboa", place.Instagram);
        Assert.Equal("Ribeirão Preto", place.City);
        Assert.Equal("SP", place.State);
        Assert.Equal("Rua A, 10", place.Address);
        Assert.Equal("pizzaria", place.SegmentHint);
        Assert.Equal(["one.test", "two.test"], calls);

        await client.SearchAsync(new PlaceSearchRequest("Ribeirão Preto", "SP", "pizzaria", null), default); // cache
        Assert.NotNull(await client.GetAsync("osm:node/1", default)); // importação sem nova consulta
        Assert.Equal(2, calls.Count);
        Assert.Equal(4, client.SearchesLeftToday());
    }

    [Fact]
    public async Task Osm_all_servers_busy_returns_friendly_error()
    {
        var calls = 0;
        var client = Osm(_ => { calls++; return new HttpResponseMessage(HttpStatusCode.TooManyRequests); });
        var result = await client.SearchAsync(new PlaceSearchRequest("Ribeirão Preto", "SP", null, null), default);
        Assert.Empty(result.Places);
        Assert.Equal(4, calls); // 2 servidores × 2 rodadas
        Assert.Contains("OpenStreetMap", result.Error);
    }

    [Fact]
    public async Task Osm_daily_limit_blocks_new_searches()
    {
        var client = Osm(_ => Json("""{"elements":[]}"""), maxPerDay: 1);
        await client.SearchAsync(new PlaceSearchRequest("Franca", "SP", null, null), default);
        var blocked = await client.SearchAsync(new PlaceSearchRequest("Batatais", "SP", null, null), default);
        Assert.Contains("Limite", blocked.Error);
        Assert.Equal(OsmPlacesClient.DefaultMaxSearchesPerDay, Osm(_ => Json("{}"), maxPerDay: 0).MaxSearchesPerDay);
    }

    [Fact]
    public async Task Without_database_list_and_create_return_conflict()
    {
        var service = new ProspectService(new ServiceCollection().BuildServiceProvider(), Osm(_ => throw new InvalidOperationException()), TimeProvider.System);
        Assert.Equal(ServiceStatus.Conflict, (await service.ListAsync()).Status);
        Assert.Equal(ServiceStatus.Conflict, (await service.CreateAsync(new UpsertProspectRequest("X", null, null, null, null, null, null, null, null, null, null, null, null, null, null, null))).Status);
        var status = service.SearchStatus();
        Assert.True(status.Enabled);
        Assert.False(status.Editable);
        Assert.Equal("osm", status.Source);
    }

    [Theory]
    [InlineData("osm:node/123", true)]
    [InlineData("osm:way/45", true)]
    [InlineData("osm:node/1;out", false)]
    [InlineData("ChIJN1t_tDeuEmsRUsoyG83frY4", false)]
    [InlineData("", false)]
    public void IsValidPlaceId(string id, bool valid) => Assert.Equal(valid, OsmPlacesClient.IsValidPlaceId(id));

    [Fact]
    public async Task Osm_search_keeps_position_of_node_and_way_center()
    {
        var client = Osm(_ => Json("""
            {"elements":[
             {"type":"node","id":1,"lat":-21.17,"lon":-47.81,"timestamp":"2014-05-14T10:20:30Z","tags":{"name":"Lanchonete do Zé","amenity":"fast_food"}},
             {"type":"way","id":2,"center":{"lat":-21.2,"lon":-47.79},"tags":{"name":"Burger da Praça","amenity":"fast_food","cuisine":"burger"}}
            ]}
            """));
        var result = await client.SearchAsync(new PlaceSearchRequest("Ribeirão Preto", "SP", "lanchonete", null), default);
        var node = result.Places.Single(p => p.PlaceId == "osm:node/1");
        var way = result.Places.Single(p => p.PlaceId == "osm:way/2");
        Assert.Equal((-21.17, -47.81), (node.Latitude, node.Longitude));
        Assert.Equal((-21.2, -47.79), (way.Latitude, way.Longitude));
        Assert.Equal(new DateTime(2014, 5, 14, 10, 20, 30, DateTimeKind.Utc), node.EditedAt);
        Assert.Equal(DateTimeKind.Utc, node.EditedAt!.Value.Kind);
        Assert.Null(way.EditedAt);
    }

    [Fact]
    public async Task Osm_coordinates_in_one_query_by_type()
    {
        string? body = null;
        var client = Osm(req =>
        {
            body = WebUtility.UrlDecode(req.Content!.ReadAsStringAsync().Result);
            return Json("""{"elements":[{"type":"node","id":5,"lat":-22.9,"lon":-47.06,"timestamp":"2016-01-23T08:00:00Z","tags":{"name":"Castro Salgaderia","amenity":"fast_food"}},{"type":"way","id":7,"center":{"lat":-22.91,"lon":-47.07}}]}""");
        });
        var points = await client.GetCoordinatesAsync(["osm:node/5", "osm:way/7", "osm:node/1;out"], default);
        Assert.Contains("node(id:5);", body);
        Assert.Contains("way(id:7);", body);
        Assert.DoesNotContain(";out\"", body);
        Assert.Equal(new PlacePoint(-22.9, -47.06, new DateTime(2016, 1, 23, 8, 0, 0, DateTimeKind.Utc), "salgaderia"), points["osm:node/5"]);
        Assert.Equal(new PlacePoint(-22.91, -47.07, null), points["osm:way/7"]);
        Assert.Contains("out center meta;", body);
        Assert.Equal(2, points.Count);
    }

    [Theory]
    [InlineData("lanchonete", "salgaderia", "salgaderia")] // busca por lanchonete trouxe uma salgaderia
    [InlineData("lanchonete", "acai", "acai")]
    [InlineData("lanchonete", "hamburgueria", "hamburgueria")]
    [InlineData("hamburgueria", "lanchonete", "hamburgueria")] // palpite genérico não troca a escolha
    [InlineData("lanchonete", null, "lanchonete")]
    [InlineData(null, "lanchonete", "lanchonete")]
    [InlineData(null, null, null)]
    public void Import_segment_prefers_what_the_map_says(string? chosen, string? hint, string? expected) =>
        Assert.Equal(expected, ProspectRules.ImportSegment(chosen, hint));

    [Theory]
    [InlineData("Rua A, 10", "Campinas", "SP", "Rua A, 10, Campinas - SP, Brasil", "endereco")]
    [InlineData(null, "Campinas", "SP", "Campinas - SP, Brasil", "cidade")]
    [InlineData("  ", "Campinas", null, "Campinas, Brasil", "cidade")]
    public void Geocode_query_prefers_address(string? address, string? city, string? state, string query, string source)
    {
        var q = ProspectRules.GeocodeQuery(address, city, state);
        Assert.Equal((query, source), q);
    }

    [Fact]
    public void City_is_picked_in_the_right_state()
    {
        (string?, string?, double, double)[] results =
        [
            ("São José", "Santa Catarina", -27.6, -48.6),
            ("Sao Jose", "São Paulo", -20.9, -49.3),
            ("São José do Rio Preto", "São Paulo", -20.8, -49.4),
        ];
        Assert.Equal(("Sao Jose", -20.9, -49.3), Catalog.Api.Services.GeoService.PickCity(results, "São José", "SP"));
        Assert.Equal(("São José", -27.6, -48.6), Catalog.Api.Services.GeoService.PickCity(results, "Sao Jose", null));
        Assert.Null(Catalog.Api.Services.GeoService.PickCity(results, "São José", "RJ")); // homônima só em outro estado
        Assert.Equal("ribeirao preto", Catalog.Api.Services.GeoService.FoldText("  Ribeirão   Preto "));
    }

    [Fact]
    public void Geocode_query_needs_city_or_address() => Assert.Null(ProspectRules.GeocodeQuery(null, " ", "SP"));

    [Theory]
    [InlineData(-22.9, -47.06, true)]
    [InlineData(0, 0, false)]
    [InlineData(40.7, -74.0, false)]
    public void Position_must_be_in_brazil(double lat, double lon, bool ok) => Assert.Equal(ok, ProspectRules.IsInBrazil(lat, lon));

    // ---------------------------------------------------------------------------------------

    private static OsmPlacesClient Osm(Func<HttpRequestMessage, HttpResponseMessage> respond, int maxPerDay = 50)
    {
        OsmPlacesClient.RetryDelay = TimeSpan.Zero;
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Prospecting:OverpassUrls"] = "https://one.test/api/interpreter, https://two.test/api/interpreter",
            ["Prospecting:MaxSearchesPerDay"] = maxPerDay.ToString(),
        }).Build();
        return new OsmPlacesClient(new FakeFactory(respond), new MemoryCache(new MemoryCacheOptions()), config, TimeProvider.System);
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class FakeFactory(Func<HttpRequestMessage, HttpResponseMessage> respond) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(respond));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
