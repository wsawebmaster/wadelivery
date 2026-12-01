using Catalog.Api.Services;

namespace Catalog.Api.Tests;

public class TrialFingerprintTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 15, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("Fulano.Silva+teste@Gmail.com", "fulanosilva@gmail.com")]
    [InlineData("f.u.l.a.n.o@googlemail.com", "fulano@gmail.com")]
    [InlineData("loja+2@empresa.com.br", "loja@empresa.com.br")]
    [InlineData("nome.sobrenome@empresa.com.br", "nome.sobrenome@empresa.com.br")]
    public void Email_canonico_junta_variacoes_do_mesmo_endereco(string input, string expected) =>
        Assert.Equal(expected, TrialFingerprint.CanonicalEmail(input));

    [Theory]
    [InlineData("")]
    [InlineData("sem-arroba")]
    [InlineData("+@gmail.com")]
    public void Email_invalido_nao_gera_impressao(string input) => Assert.Null(TrialFingerprint.CanonicalEmail(input));

    [Fact]
    public void Telefone_com_e_sem_DDI_e_documento_formatado_dao_o_mesmo_hash()
    {
        var a = TrialFingerprint.Compute("sal", "12.345.678/0001-95", "(11) 91234-5678", "a@b.com", "01001-000", "10");
        var b = TrialFingerprint.Compute("sal", "12345678000195", "5511912345678", "A@B.com", "01001000", " 10 ");
        Assert.Equal(a, b);
        Assert.Equal(4, a.Count);
    }

    [Fact]
    public void Sal_diferente_muda_o_hash_e_o_valor_nao_aparece()
    {
        var a = TrialFingerprint.Hash(TrialFingerprint.Phone, "5511912345678", "s1");
        var b = TrialFingerprint.Hash(TrialFingerprint.Phone, "5511912345678", "s2");
        Assert.NotEqual(a, b);
        Assert.Equal(64, a.Length);
        Assert.DoesNotContain("912345678", a);
    }

    [Fact]
    public void Campos_vazios_e_endereco_sem_numero_sao_ignorados()
    {
        var prints = TrialFingerprint.Compute("sal", null, "11912345678", "a@b.com", "01001000", "S/N");
        Assert.Equal([TrialFingerprint.Phone, TrialFingerprint.Email], prints.Select(p => p.Kind));
    }

    [Fact]
    public void Sem_coincidencia_nasce_no_teste_e_guarda_o_plano_pago_escolhido()
    {
        var d = TrialFingerprint.Decide([], weakSignal: false, "crescimento", Now);
        Assert.True(d.TrialGranted);
        Assert.Equal(PlanCatalog.Starter, d.Plan);
        Assert.True(d.Billing.Courtesy);
        Assert.Equal(Now.AddDays(PlanCatalog.TrialDays), d.Billing.CourtesyUntil);
        Assert.Equal("crescimento", d.RequestedPlan);
        Assert.False(d.RepeatSuspect);
    }

    [Fact]
    public void Sinal_fraco_so_marca_e_mantem_o_teste()
    {
        var other = Guid.NewGuid();
        var d = TrialFingerprint.Decide([(TrialFingerprint.Address, other)], weakSignal: true, null, Now);
        Assert.True(d.TrialGranted);
        Assert.True(d.RepeatSuspect);
        Assert.Null(d.DeniedFrom);
    }

    [Fact]
    public void Coincidencia_forte_nasce_no_Essencial_com_mensalidade_pendente_hoje()
    {
        var first = Guid.NewGuid();
        var d = TrialFingerprint.Decide(
            [(TrialFingerprint.Email, Guid.NewGuid()), (TrialFingerprint.Phone, first)], weakSignal: false, null, Now);
        Assert.False(d.TrialGranted);
        Assert.Equal("essencial", d.Plan);
        Assert.Equal(100m, d.Billing.MonthlyFee);
        Assert.False(d.Billing.Courtesy);
        Assert.Null(d.Billing.CourtesyUntil);
        Assert.Equal(Now.Date, d.Billing.NextDueAt);
        Assert.Equal("pending", d.Billing.PaymentStatus);
        // O telefone vem antes do e-mail na prioridade do motivo.
        Assert.Equal(TrialFingerprint.Phone, d.DeniedReason);
        Assert.Equal(first, d.DeniedFrom);
        Assert.Null(d.RequestedPlan);
        Assert.True(d.RepeatSuspect);
    }

    [Fact]
    public void Coincidencia_forte_com_plano_pago_escolhido_nasce_nele()
    {
        var d = TrialFingerprint.Decide([(TrialFingerprint.Document, Guid.NewGuid())], false, "pro", Now);
        Assert.Equal("pro", d.Plan);
        Assert.Equal(230m, d.Billing.MonthlyFee);
        Assert.Equal(TrialFingerprint.Document, d.DeniedReason);
    }

    [Fact]
    public void Plano_de_teste_escolhido_nao_vale_quando_o_teste_ja_foi_usado()
    {
        var d = TrialFingerprint.Decide([(TrialFingerprint.Email, Guid.NewGuid())], false, "starter", Now);
        Assert.Equal("essencial", d.Plan);
    }
}
