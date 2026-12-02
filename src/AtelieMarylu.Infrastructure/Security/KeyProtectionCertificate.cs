using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AtelieMarylu.Infrastructure.Security;

// Carrega o certificado que protege as chaves do Data Protection (AML-0051).
//
// Roda dentro do AddInfrastructure, ANTES de a aplicação existir. Por isso nunca lança exceção: um problema vira
// a mensagem em "error", que o ValidateOnStart transforma em erro de configuração. Assim ele aparece no
// --check-config do deploy, junto com os outros erros, e a loja antiga continua no ar.
public static class KeyProtectionCertificate
{
    // Usuário com que a loja roda no container (USER da Dockerfile). O .pfx no servidor precisa pertencer a ele.
    // Um número só, conferido contra a Dockerfile pelo DeploySafetyTests
    public const int ContainerUserId = 1654;

    // Devolve o certificado pronto para uso, ou null. Três situações:
    // - não configurado (CertificatePath vazio): null e error = null. Se isso é permitido ou não depende do
    //   ambiente, e quem decide é a validação no AddInfrastructure, não este método;
    // - configurado e utilizável: o certificado e error = null;
    // - configurado mas inutilizável: null e error com a explicação para quem corrige o .env.producao.
    public static X509Certificate2? Load(KeyProtectionOptions options, out string? error)
    {
        error = null;
        if (!options.IsConfigured)
            return null;

        // O caminho na mensagem é o de DENTRO do container: no servidor, o arquivo de verdade é o DATAPROTECTION_CERT_ARQUIVO
        var path = options.CertificatePath;
        if (!File.Exists(path))
        {
            error = $"O certificado do Data Protection não foi encontrado em {path}. Confira DATAPROTECTION_CERT_ARQUIVO " +
                "no .env.producao e se o .pfx está no servidor (seção 4.21 do manual).";
            return null;
        }

        // Ler e abrir em duas etapas: o LoadPkcs12FromFile embrulha o erro de permissão numa CryptographicException,
        // e quem está no servidor leria "senha errada" quando o problema é o dono do arquivo
        byte[] pfx;
        try
        {
            pfx = File.ReadAllBytes(path);
        }
        // O arquivo existe, mas o usuário da loja (ContainerUserId) não pode lê-lo: o erro mais provável do primeiro deploy
        catch (UnauthorizedAccessException)
        {
            error = $"A loja não tem permissão para ler {path}. No servidor, o arquivo de DATAPROTECTION_CERT_ARQUIVO " +
                $"precisa pertencer ao uid {ContainerUserId} (sudo chown {ContainerUserId}:{ContainerUserId} e chmod 400).";
            return null;
        }
        // Erro de disco ou arquivo removido entre o Exists e a leitura. Escapando daqui, sairia como exceção crua antes
        // da conferência de configuração, em texto fora do JSON que o filtro do deploy procura
        catch (IOException)
        {
            error = $"Não foi possível ler {path}. Confira o arquivo de DATAPROTECTION_CERT_ARQUIVO no servidor.";
            return null;
        }

        X509Certificate2 certificate;
        try
        {
            certificate = X509CertificateLoader.LoadPkcs12(pfx, options.CertificatePassword);
        }
        // Senha errada e arquivo que não é .pfx chegam iguais. A mensagem da exceção fica de fora: não ajuda quem
        // corrige o .env, e a senha nunca pode ir para o log
        catch (CryptographicException)
        {
            error = "Não foi possível abrir o certificado do Data Protection: a senha está errada ou o arquivo não é um .pfx. " +
                "Confira DATAPROTECTION_CERT_SENHA e DATAPROTECTION_CERT_ARQUIVO no .env.producao.";
            return null;
        }
        finally
        {
            // O .pfx traz a chave privada (cifrada pela senha): não precisa ficar na memória depois de aberto
            CryptographicOperations.ZeroMemory(pfx);
        }

        // Daqui em diante, o certificado só sai vivo pelo caminho de sucesso: qualquer outro (recusa ou exceção) o
        // descarta no finally. A exceção vem de uma chave corrompida dentro do .pfx (GetRSAPublicKey) e vira erro de
        // configuração, como as outras: escapando, a loja cairia antes da conferência, com um erro cru no log
        var accepted = false;
        try
        {
            error = Problem(certificate);
            accepted = error is null;
            return accepted ? certificate : null;
        }
        catch (CryptographicException)
        {
            error = "A chave dentro do certificado do Data Protection está corrompida. Gere o .pfx de novo pela seção 4.21 do manual (DATAPROTECTION_CERT_ARQUIVO).";
            return null;
        }
        finally
        {
            if (!accepted)
                certificate.Dispose();
        }
    }

    // Os motivos para recusar um .pfx que abriu. A validade (NotAfter) NÃO é conferida, de propósito: o Data Protection
    // não usa a cadeia nem as datas do certificado, só o par de chaves. Recusar um certificado vencido derrubaria a loja
    // num dia qualquer, sem nenhum ganho de segurança. O que protege é o .pfx não sair do servidor e do cofre.
    private static string? Problem(X509Certificate2 certificate)
    {
        // Sem a chave privada, as chaves novas seriam cifradas e a loja nunca mais conseguiria abri-las
        if (!certificate.HasPrivateKey)
            return "O certificado do Data Protection não tem a chave privada (foi exportado como .cer ou .crt?). " +
                "Gere o .pfx de novo pela seção 4.21 do manual (DATAPROTECTION_CERT_ARQUIVO).";

        using var rsa = certificate.GetRSAPublicKey();

        // O Data Protection cifra a chave com RSA: com outra curva (ex.: ECDSA), falharia só na hora de gravar
        if (rsa is null)
            return "O certificado do Data Protection precisa ter chave RSA. Gere o .pfx de novo pela seção 4.21 do manual (DATAPROTECTION_CERT_ARQUIVO).";

        // Mínimo atual do NIST (SP 800-131A) e da OWASP para RSA. O manual gera com 3072
        if (rsa.KeySize < MinimumRsaKeySize)
            return $"A chave RSA do certificado do Data Protection tem {rsa.KeySize} bits; o mínimo é {MinimumRsaKeySize}. " +
                "Gere o .pfx de novo pela seção 4.21 do manual (DATAPROTECTION_CERT_ARQUIVO).";

        return null;
    }

    private const int MinimumRsaKeySize = 2048;
}
