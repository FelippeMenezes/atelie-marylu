using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using AtelieMarylu.Infrastructure;
using AtelieMarylu.Infrastructure.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AtelieMarylu.Tests;

// Chaves do Data Protection protegidas por certificado (AML-0051): um dump do banco, sozinho, não serve para forjar
// o login de ninguém. Os certificados são gerados aqui mesmo, em arquivos temporários.
public sealed class KeyProtectionTests : IDisposable
{
    private const string Password = "senha-de-teste-123";
    private readonly string _folder = Directory.CreateTempSubdirectory("atelie-dp-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // ---- Carregar o certificado ----

    [Fact]
    public void Not_configured_is_not_an_error_here()
    {
        // Se é permitido ou não, quem decide é a validação por ambiente (testes de registro, abaixo)
        Assert.Null(KeyProtectionCertificate.Load(new KeyProtectionOptions(), out var error));
        Assert.Null(error);
    }

    [Fact]
    public void Valid_rsa_pfx_is_loaded_with_its_private_key()
    {
        using var certificate = KeyProtectionCertificate.Load(Options(WriteRsaPfx()), out var error);

        Assert.Null(error);
        Assert.NotNull(certificate);
        Assert.True(certificate.HasPrivateKey);
    }

    [Fact]
    public void Missing_file_is_reported()
    {
        var certificate = KeyProtectionCertificate.Load(Options(Path.Join(_folder, "nao-existe.pfx")), out var error);

        Assert.Null(certificate);
        Assert.Contains("DATAPROTECTION_CERT_ARQUIVO", error);
    }

    // A mensagem vai para o log e para a tela do deploy: nunca pode trazer a senha
    [Fact]
    public void Wrong_password_is_reported_without_leaking_it()
    {
        const string wrong = "senha-errada-456";
        var certificate = KeyProtectionCertificate.Load(Options(WriteRsaPfx(), wrong), out var error);

        Assert.Null(certificate);
        Assert.Contains("DATAPROTECTION_CERT_SENHA", error);
        Assert.DoesNotContain(wrong, error);
        Assert.DoesNotContain(Password, error);
    }

    // Um .pfx exportado sem a chave privada cifraria as chaves novas, mas a loja nunca conseguiria abri-las:
    // todo login cairia na próxima vez que a loja reiniciasse
    [Fact]
    public void Certificate_without_private_key_is_reported()
    {
        using var full = CreateRsaCertificate();
        using var publicOnly = X509CertificateLoader.LoadCertificate(full.RawData);
        var path = Path.Join(_folder, "sem-chave.pfx");
        File.WriteAllBytes(path, new X509Certificate2Collection(publicOnly).Export(X509ContentType.Pkcs12, Password)!);

        var certificate = KeyProtectionCertificate.Load(Options(path), out var error);

        Assert.Null(certificate);
        Assert.Contains("chave privada", error);
    }

    // O Data Protection cifra a chave com RSA: com um certificado de curva elíptica, falharia só na hora de gravar
    [Fact]
    public void Non_rsa_certificate_is_reported()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var certificate = new CertificateRequest("CN=Teste EC", key, HashAlgorithmName.SHA256)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var path = Path.Join(_folder, "ec.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pkcs12, Password));

        var loaded = KeyProtectionCertificate.Load(Options(path), out var error);

        Assert.Null(loaded);
        Assert.Contains("RSA", error);
    }

    // RSA com menos de 2048 bits já não é considerada segura (NIST SP 800-131A)
    [Fact]
    public void Weak_rsa_key_is_reported()
    {
        using var key = RSA.Create(1024);
        using var certificate = new CertificateRequest("CN=Teste fraco", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var path = Path.Join(_folder, "fraco.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pkcs12, Password));

        var loaded = KeyProtectionCertificate.Load(Options(path), out var error);

        Assert.Null(loaded);
        Assert.Contains("2048", error);
    }

    // O erro mais provável do primeiro deploy: o .pfx do usuário atelie, ilegível para o usuário da loja no container
    [Fact]
    public void Unreadable_file_points_to_the_owner_fix()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
            return; // sem permissões Unix, ou o root lê tudo

        var path = WriteRsaPfx();
        File.SetUnixFileMode(path, UnixFileMode.None);

        var certificate = KeyProtectionCertificate.Load(Options(path), out var error);

        Assert.Null(certificate);
        Assert.Contains("1654", error);
    }

    // Um certificado vencido continua valendo de propósito: o Data Protection não usa as datas, e recusá-lo
    // derrubaria a loja num dia qualquer
    [Fact]
    public void Expired_certificate_is_still_accepted()
    {
        using var key = RSA.Create(2048);
        using var expired = new CertificateRequest("CN=Teste vencido", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-2), DateTimeOffset.UtcNow.AddYears(-1));
        var path = Path.Join(_folder, "vencido.pfx");
        File.WriteAllBytes(path, expired.Export(X509ContentType.Pkcs12, Password));

        using var loaded = KeyProtectionCertificate.Load(Options(path), out var error);

        Assert.Null(error);
        Assert.NotNull(loaded);
    }

    // ---- Registro: obrigatório fora de Development ----

    [Fact]
    public void Production_without_certificate_refuses_to_start()
    {
        using var services = Build(Environments.Production, certificatePath: null);

        // É isto que o ValidateOnStart executa quando a aplicação sobe (e o --check-config do deploy)
        var ex = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<KeyProtectionOptions>>().Value);
        Assert.Contains("DATAPROTECTION_CERT_ARQUIVO", ex.Message);
    }

    [Fact]
    public void Production_with_a_broken_certificate_refuses_to_start()
    {
        using var services = Build(Environments.Production, Path.Join(_folder, "nao-existe.pfx"));

        var ex = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<KeyProtectionOptions>>().Value);
        Assert.Contains("DATAPROTECTION_CERT_ARQUIVO", ex.Message);
    }

    [Fact]
    public void Development_without_certificate_still_starts()
    {
        using var services = Build(Environments.Development, certificatePath: null);

        Assert.False(services.GetRequiredService<IOptions<KeyProtectionOptions>>().Value.IsConfigured);
    }

    // ---- O que importa de verdade: o que fica gravado ----

    [Fact]
    public void Keys_are_stored_encrypted_and_only_the_certificate_opens_them()
    {
        var pfx = WriteRsaPfx();
        var repository = new MemoryXmlRepository();

        string protectedText;
        using (var store = Build(Environments.Production, pfx, repository))
            protectedText = store.GetRequiredService<IDataProtectionProvider>().CreateProtector("teste").Protect("login da cliente");

        // O XML gravado (o que vai para a tabela DataProtectionKeys e para o dump) não tem o segredo aberto
        var key = Assert.Single(repository.GetAllElements());
        Assert.DoesNotContain(key.Descendants(), e => e.Name.LocalName == "masterKey");
        Assert.Contains(key.Descendants(), e => e.Name.LocalName == "EncryptedData");

        // A loja, reiniciada com o mesmo certificado, abre a chave
        using (var restarted = Build(Environments.Production, pfx, repository))
            Assert.Equal("login da cliente", restarted.GetRequiredService<IDataProtectionProvider>().CreateProtector("teste").Unprotect(protectedText));

        // Quem tem só o dump (sem o .pfx) não abre
        using var thief = Build(Environments.Development, certificatePath: null, repository);
        Assert.ThrowsAny<CryptographicException>(() =>
            thief.GetRequiredService<IDataProtectionProvider>().CreateProtector("teste").Unprotect(protectedText));
    }

    // Rollback: se o AML-0051 for desfeito, o código antigo (sem certificado) encontra no banco chaves que não abre.
    // A loja precisa continuar funcionando com uma chave nova (todo mundo sai da conta), e não cair
    [Fact]
    public void Rolling_back_without_the_certificate_keeps_the_store_working()
    {
        var repository = new MemoryXmlRepository();
        using (var withCertificate = Build(Environments.Production, WriteRsaPfx(), repository))
            withCertificate.GetRequiredService<IDataProtectionProvider>().CreateProtector("teste").Protect("antes");

        using var rolledBack = Build(Environments.Development, certificatePath: null, repository);
        var protector = rolledBack.GetRequiredService<IDataProtectionProvider>().CreateProtector("teste");

        Assert.Equal("depois", protector.Unprotect(protector.Protect("depois")));
        Assert.Equal(2, repository.GetAllElements().Count);
    }

    // ---- Apoio ----

    private static KeyProtectionOptions Options(string path, string password = Password) =>
        new() { CertificatePath = path, CertificatePassword = password };

    private static X509Certificate2 CreateRsaCertificate()
    {
        using var key = RSA.Create(2048);
        return new CertificateRequest("CN=Teste Atelie", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
    }

    private string WriteRsaPfx()
    {
        using var certificate = CreateRsaCertificate();
        var path = Path.Join(_folder, $"{Guid.NewGuid():N}.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pkcs12, Password));
        return path;
    }

    private static ServiceProvider Build(string environment, string? certificatePath, IXmlRepository? repository = null)
    {
        var settings = new Dictionary<string, string?>
        {
            // Só para o registro do DbContext; nenhum teste aqui conecta no banco
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=nao-usado",
        };
        if (certificatePath is not null)
        {
            settings["DataProtection:CertificatePath"] = certificatePath;
            settings["DataProtection:CertificatePassword"] = Password;
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new TestHostEnvironment(environment));
        // No lugar da tabela DataProtectionKeys (registrado depois, vence o PersistKeysToDbContext)
        if (repository is not null)
            services.Configure<KeyManagementOptions>(o => o.XmlRepository = repository);
        return services.BuildServiceProvider();
    }

    private sealed class MemoryXmlRepository : IXmlRepository
    {
        private readonly List<XElement> _elements = [];

        public IReadOnlyCollection<XElement> GetAllElements()
        {
            lock (_elements)
                return _elements.Select(e => new XElement(e)).ToList();
        }

        public void StoreElement(XElement element, string friendlyName)
        {
            lock (_elements)
                _elements.Add(new XElement(element));
        }
    }
}
