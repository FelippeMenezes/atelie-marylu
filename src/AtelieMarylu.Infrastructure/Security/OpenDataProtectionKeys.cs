using AtelieMarylu.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace AtelieMarylu.Infrastructure.Security;

// Apaga as chaves do Data Protection gravadas SEM proteção, de antes do certificado (AML-0051).
//
// Por que apagar, e não esperar vencer: uma chave vencida (90 dias) deixa de assinar cookies novos, mas continua
// ABRINDO os antigos enquanto estiver no banco. Quem tivesse um dump de antes do certificado poderia forjar o login
// de qualquer conta para sempre. Apagar encerra isso; o efeito colateral é todo mundo entrar de novo, uma vez.
//
// Roda no DatabaseSeeder, antes do app.Run(): o Data Protection só carrega as chaves no primeiro uso e as guarda
// em memória por até 24 h. Depois disso, a chave aberta continuaria em uso mesmo apagada do banco.
public static class OpenDataProtectionKeys
{
    // Numa chave aberta, o segredo é o elemento <masterKey>. Na protegida, ele vira <encryptedSecret>, com o conteúdo
    // em base64, que nunca tem "<": uma chave cifrada não tem como ser confundida com uma aberta
    public const string OpenMarker = "<masterKey";

    // Devolve quantas apagou. Sem certificado, nunca apaga: em Development a loja apagaria a própria chave a cada
    // reinício (e todo mundo sairia da conta a cada execução)
    public static Task<int> DeleteAsync(ApplicationDbContext db, KeyProtectionOptions options, CancellationToken cancellationToken = default) =>
        options.IsConfigured
            ? db.DataProtectionKeys.Where(k => k.Xml != null && k.Xml.Contains(OpenMarker)).ExecuteDeleteAsync(cancellationToken)
            : Task.FromResult(0);
}
