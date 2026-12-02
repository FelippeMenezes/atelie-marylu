namespace AtelieMarylu.Infrastructure.Security;

// Certificado que protege as chaves do Data Protection gravadas no banco (seção "DataProtection", AML-0051).
// Essas chaves assinam o cookie de login e os links de "esqueci minha senha". Sem proteção, quem tivesse um dump
// do banco conseguiria forjar o login de qualquer conta, inclusive a do Admin.
//
// Em produção, o .pfx fica FORA do banco: um arquivo montado só para leitura no container, com a senha no
// .env.producao (DATAPROTECTION_CERT_ARQUIVO e DATAPROTECTION_CERT_SENHA). É obrigatório fora de Development.
public class KeyProtectionOptions
{
    public const string SectionName = "DataProtection";

    // Caminho do .pfx visto de DENTRO do container (no compose: /app/segredos/dataprotection.pfx)
    public string CertificatePath { get; set; } = "";

    public string CertificatePassword { get; set; } = "";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(CertificatePath);
}
