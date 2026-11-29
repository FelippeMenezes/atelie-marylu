using System.Net.Mail;

namespace AtelieMarylu.Domain.Text;

// Regra única para os e-mails de contato que a PRÓPRIA LOJA configura (AML-0048): o Store:ContactEmail (canal de
// privacidade nas políticas, link mailto: e destinatário do aviso de cancelamento) e o MelhorEnvio:ContactEmail
// (vai no cabeçalho User-Agent de cada cotação).
//
// Por que mais estrita que a RFC: o MailAddress segue a RFC 5322, feita para cabeçalhos de e-mail e permissiva de
// propósito. Ela aceita "contato@ateliemarylu" (esqueceram o .com.br), "contato@localhost", IP no lugar do domínio
// e parte local com aspas e espaços. Com qualquer um deles a loja subiria com um canal de contato morto. Para o
// e-mail DA CLIENTE a loja seria tolerante (recusar um endereço válido custa uma venda); para a configuração da loja,
// ser estrita só custa corrigir o .env, e o erro aparece quando a aplicação sobe.
//
// Não serve para o e-mail que a cliente digita: esse continua com a validação do Identity.
public static class ContactEmailAddress
{
    public const int MaxLength = 254;       // um endereço inteiro (RFC 5321)
    private const int MaxLocalLength = 64;  // a parte antes do @ (RFC 5321)
    private const int MaxLabelLength = 63;  // cada parte do domínio entre pontos (RFC 1035)

    public static bool IsValid(string? value)
    {
        // O endereço lido precisa ser a string inteira: recusa nome junto ("Loja <x@y>", que quebra o mailto:),
        // espaços, quebras de linha (injeção de cabeçalho) e listas ("a@x, b@y"). Null vem de "ContactEmail": null.
        if (value is not { Length: > 0 and <= MaxLength }
            || !MailAddress.TryCreate(value, out var address)
            || address.Address != value)
            return false;

        var local = address.User;
        var labels = address.Host.Split('.');

        return local.Length <= MaxLocalLength
            && local.All(IsLocalPartChar)                // só ASCII: recusa aspas, invisíveis e outros alfabetos
            && local[0] != '.' && local[^1] != '.' && !local.Contains("..") // ponto nas pontas ou repetido
            && labels.Length >= 2                        // precisa de ponto: recusa "localhost" e o domínio sem .com.br
            && labels.All(IsDomainLabel)                 // recusa o ponto no fim, colchetes de IP e hífen nas pontas
            && !labels[^1].All(char.IsAsciiDigit);       // a terminação não é só número: recusa um IP solto (127.0.0.1)
    }

    // Uma parte do domínio: letras de a a z, dígitos e hífen, sem hífen nas pontas, mais os acentos que o registro.br
    // aceita (como em ateliê.com.br). Não usa char.IsLetterOrDigit, que aceita qualquer alfabeto: um "а" cirílico,
    // idêntico ao latino na tela, passaria num valor colado de outro lugar, e o canal de contato ficaria morto.
    private static bool IsDomainLabel(string label) =>
        label.Length is > 0 and <= MaxLabelLength
        && label[0] != '-' && label[^1] != '-'
        && label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || BrazilianAccentedLetters.Contains(char.ToLowerInvariant(c)));

    // Caracteres com acento que o registro.br permite em nomes de domínio
    private const string BrazilianAccentedLetters = "àáâãéêíóôõúüç";

    // A parte antes do @: só o que a RFC 5322 permite fora de aspas (letras e dígitos ASCII, ponto e estes sinais).
    // O MailAddress também aceita Unicode ali, e com isso passavam o espaço de largura zero (\u200b) e o espaço não
    // separável (\u00a0), que vêm junto ao copiar um e-mail de uma página ou do WhatsApp e ficam invisíveis no .env,
    // e o "с" cirílico, idêntico ao latino. O ponto nas pontas ou repetido é conferido à parte: o MailAddress aceita
    // "contato.@..." (o ContactEmailAddressTests prova).
    private static bool IsLocalPartChar(char c) => char.IsAsciiLetterOrDigit(c) || LocalPartSymbols.Contains(c);

    private const string LocalPartSymbols = ".!#$%&'*+/=?^_`{|}~-";
}
