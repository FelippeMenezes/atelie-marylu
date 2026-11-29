using System.Globalization;
using AtelieMarylu.Web.Components.Pages.Legal;
using AtelieMarylu.Web.Configuration;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AtelieMarylu.Tests;

// Os Termos mostram o desconto do PIX e as parcelas lidos do ShopOptions, os mesmos do checkout (AML-0047).
// Os testes trocam as duas culturas: a de textos (UI), que escolhe o idioma, e a de números, que escolhe a vírgula.
public class LegalPagesTests : BunitContext
{
    private readonly CultureInfo _previousCulture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _previousUiCulture = CultureInfo.CurrentUICulture;

    public LegalPagesTests() => Services.AddLocalization(options => options.ResourcesPath = "Resources");

    protected override void Dispose(bool disposing)
    {
        CultureInfo.CurrentCulture = _previousCulture;
        CultureInfo.CurrentUICulture = _previousUiCulture;
        base.Dispose(disposing);
    }

    private string RenderTerms(string culture, decimal pixDiscount = 2.5m, int installments = 3)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);
        Services.AddSingleton(Options.Create(new ShopOptions { PixDiscountPercent = pixDiscount, InterestFreeInstallments = installments }));
        return Render<TermsOfUse>().Markup;
    }

    [Theory]
    [InlineData("pt-BR", "PIX (com 2,5% de desconto)")]
    [InlineData("es", "PIX (con 2,5 % de descuento)")]
    [InlineData("en", "PIX (with a 2.5% discount)")]
    public void Pix_discount_uses_the_decimal_separator_of_the_language(string culture, string expected) =>
        Assert.Contains(expected, RenderTerms(culture));

    [Fact]
    public void Shows_the_interest_free_installments_from_the_configuration() =>
        Assert.Contains("em até 3 vezes sem juros", RenderTerms("pt-BR"));

    [Fact]
    public void Single_installment_is_not_called_interest_free_installments()
    {
        var markup = RenderTerms("pt-BR", installments: 1);

        Assert.Contains("o pagamento é à vista", markup);
        Assert.DoesNotContain("sem juros", markup);
    }

    [Fact]
    public void Without_pix_discount_the_page_does_not_promise_one()
    {
        var markup = RenderTerms("pt-BR", pixDiscount: 0);

        Assert.Contains("Aceitamos PIX e cartão de crédito", markup);
        Assert.DoesNotContain("de desconto)", markup);
    }
}
