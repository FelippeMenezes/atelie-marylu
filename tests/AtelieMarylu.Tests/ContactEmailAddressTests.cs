using AtelieMarylu.Domain.Text;

namespace AtelieMarylu.Tests;

// A regra do e-mail de contato que a loja configura (Store e Melhor Envio). Os casos recusados são os erros de
// configuração que o MailAddress sozinho deixaria passar, testados de verdade na revisão do AML-0048.
public class ContactEmailAddressTests
{
    [Theory]
    [InlineData("contato@ateliemarylu.com.br")]
    [InlineData("loja@teste.local")]
    [InlineData("nome.sobrenome+loja@gmail.com")]
    [InlineData("contato@ateliê.com.br")]        // domínio com acento (IDN) é válido no .br
    [InlineData("CONTATO@ATELIEMARYLU.COM.BR")]
    [InlineData("d'avila.loja_1@ateliemarylu.com.br")]   // apóstrofo, ponto e sublinhado são permitidos pela RFC
    public void Accepts_an_ordinary_address(string email) => Assert.True(ContactEmailAddress.IsValid(email));

    [Theory]
    [InlineData(null)]                                            // "ContactEmail": null na configuração
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("contato")]
    [InlineData("contato@ateliemarylu")]                          // esqueceram o .com.br
    [InlineData("contato@localhost")]
    [InlineData("contato@[127.0.0.1]")]
    [InlineData("contato@127.0.0.1")]
    [InlineData("\"a b\"@ateliemarylu.com.br")]                    // parte local com aspas e espaço
    [InlineData("contato@ateliemarylu.com.br.")]                  // ponto no fim
    [InlineData("contato@-ateliemarylu.com.br")]
    [InlineData("contato@ateliemarylu-.com.br")]
    [InlineData("contato@ateliemarylu..com.br")]
    [InlineData("Loja <contato@ateliemarylu.com.br>")]            // nome junto quebra o mailto:
    [InlineData("contato@ateliemarylu.com.br, outro@x.com")]
    [InlineData(" contato@ateliemarylu.com.br")]
    [InlineData("contato@ateliemarylu.com.br\r\nBcc: z@x.com")]    // injeção de cabeçalho (e-mail e User-Agent)
    [InlineData("contato(comentario)@ateliemarylu.com.br")]
    [InlineData("contato@\u0430teliemarylu.com.br")]                // "а" cirílico, idêntico ao latino na tela
    [InlineData("contato@ateliemarylu.com.\u0628r")]                // letra de outro alfabeto na terminação
    [InlineData("contato@ateliemarylu\u0661.com.br")]               // dígito arábico-índico
    [InlineData("\u0441ontato@ateliemarylu.com.br")]                // "с" cirílico na parte local
    [InlineData("contato\u200b@ateliemarylu.com.br")]               // espaço de largura zero (invisível), vem ao copiar
    [InlineData("contato\u00a0@ateliemarylu.com.br")]               // espaço não separável, vem ao copiar
    [InlineData("cont\u00e1to@ateliemarylu.com.br")]                // acento na parte local
    [InlineData(".contato@ateliemarylu.com.br")]                  // ponto nas pontas ou repetido
    [InlineData("contato.@ateliemarylu.com.br")]
    [InlineData("con..tato@ateliemarylu.com.br")]
    public void Refuses_what_would_leave_the_store_without_a_working_contact(string? email) =>
        Assert.False(ContactEmailAddress.IsValid(email));

    // Limites da RFC 5321: 254 no endereço inteiro e 64 antes do @
    [Theory]
    [InlineData(254, true)]
    [InlineData(255, false)]
    public void Address_length_limit(int length, bool valid)
    {
        var email = EmailOfLength(length);

        Assert.Equal(length, email.Length);
        Assert.Equal(valid, ContactEmailAddress.IsValid(email));
    }

    [Theory]
    [InlineData(64, true)]
    [InlineData(65, false)]
    public void Local_part_length_limit(int length, bool valid) =>
        Assert.Equal(valid, ContactEmailAddress.IsValid(new string('a', length) + "@ateliemarylu.com.br"));

    [Theory]
    [InlineData(63, true)]
    [InlineData(64, false)]
    public void Domain_label_length_limit(int length, bool valid) =>
        Assert.Equal(valid, ContactEmailAddress.IsValid("contato@" + new string('a', length) + ".com.br"));

    // Endereço realista do tamanho pedido: parte local curta e o domínio crescendo em rótulos de até 63 caracteres
    private static string EmailOfLength(int length)
    {
        const string local = "contato@";
        const string domain = "ateliemarylu.com.br";
        var labels = new List<string>();
        var missing = length - local.Length - domain.Length;
        while (missing > 0)
        {
            var label = Math.Min(63, missing - 1);   // cada rótulo vem com o ponto que o separa do próximo
            labels.Add(new string('a', label));
            missing -= label + 1;
        }
        return local + string.Join('.', [.. labels, domain]);
    }
}
