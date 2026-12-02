using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using AtelieMarylu.Infrastructure.Data;
using AtelieMarylu.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AtelieMarylu.Tests.Integration;

// Limpeza das chaves de login gravadas sem proteção (AML-0051), no Postgres de verdade. As chaves são geradas pelo
// próprio Data Protection, com e sem certificado, para o teste não depender de um XML escrito à mão.
public class OpenDataProtectionKeysTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static readonly KeyProtectionOptions WithCertificate = new() { CertificatePath = "/app/segredos/dataprotection.pfx" };

    [FactWithDatabase]
    public async Task Deletes_only_the_open_keys_when_the_certificate_is_configured()
    {
        var (open, encrypted) = await SeedOneOpenAndOneEncryptedKeyAsync();

        await using var db = database.CreateDbContext();
        var removed = await OpenDataProtectionKeys.DeleteAsync(db, WithCertificate);

        Assert.Equal(1, removed);
        var remaining = await db.DataProtectionKeys.AsNoTracking().Select(k => k.Id).ToListAsync();
        Assert.Equal([encrypted], remaining);
        Assert.DoesNotContain(open, remaining);
    }

    // A trava mais importante: em Development (sem certificado), apagar a cada subida deslogaria todo mundo a cada execução
    [FactWithDatabase]
    public async Task Never_deletes_without_a_certificate()
    {
        await SeedOneOpenAndOneEncryptedKeyAsync();

        await using var db = database.CreateDbContext();
        var removed = await OpenDataProtectionKeys.DeleteAsync(db, new KeyProtectionOptions());

        Assert.Equal(0, removed);
        Assert.Equal(2, await db.DataProtectionKeys.CountAsync());
    }

    // Roda a cada subida: na segunda vez, não há o que apagar, e ninguém sai da conta de novo
    [FactWithDatabase]
    public async Task Is_idempotent()
    {
        await SeedOneOpenAndOneEncryptedKeyAsync();
        await using var db = database.CreateDbContext();

        Assert.Equal(1, await OpenDataProtectionKeys.DeleteAsync(db, WithCertificate));
        Assert.Equal(0, await OpenDataProtectionKeys.DeleteAsync(db, WithCertificate));
    }

    // O caminho de verdade: a limpeza acontece no DatabaseSeeder, na subida. Sem este teste, apagar a chamada de lá
    // não quebraria nada, e o buraco (dump antigo forjando login) voltaria em silêncio
    [FactWithDatabase]
    public async Task Startup_seeder_deletes_the_open_keys_only_with_the_certificate()
    {
        await SeedOneOpenAndOneEncryptedKeyAsync();
        await RunSeederAsync(certificatePath: null);
        await using (var db = database.CreateDbContext())
            Assert.Equal(2, await db.DataProtectionKeys.CountAsync());

        await RunSeederAsync(WithCertificate.CertificatePath);

        await using var after = database.CreateDbContext();
        var remaining = await after.DataProtectionKeys.AsNoTracking().Select(k => k.Xml).ToListAsync();
        Assert.Single(remaining);
        Assert.DoesNotContain(OpenDataProtectionKeys.OpenMarker, remaining[0]);
    }

    private async Task RunSeederAsync(string? certificatePath)
    {
        await using var probe = database.CreateDbContext();
        var connection = probe.Database.GetConnectionString();
        var settings = new Dictionary<string, string?>();
        if (certificatePath is not null)
            settings["DataProtection:CertificatePath"] = certificatePath;

        // Só o que o DatabaseSeeder usa; sem migrations (o banco de teste já está migrado) e sem Admin inicial
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddOptions<KeyProtectionOptions>().BindConfiguration(KeyProtectionOptions.SectionName);
        services.AddDbContext<ApplicationDbContext>(o => o.UseNpgsql(connection));
        services.AddDataProtection();
        services.AddIdentityCore<ApplicationUser>(o => o.Stores.SchemaVersion = IdentitySchemaVersions.Version2)
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>();
        await using var provider = services.BuildServiceProvider();

        await DatabaseSeeder.RunAsync(provider, isDevelopment: false);
    }

    private async Task<(int Open, int Encrypted)> SeedOneOpenAndOneEncryptedKeyAsync()
    {
        await using var db = database.CreateDbContext();
        await db.DataProtectionKeys.ExecuteDeleteAsync();

        var openXml = GenerateKeyXml(certificate: null);
        using var rsa = RSA.Create(2048);
        using var certificate = new CertificateRequest("CN=Teste", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var encryptedXml = GenerateKeyXml(certificate);

        // Confere a premissa do marcador nas chaves reais, e não só no comentário do código
        Assert.Contains(OpenDataProtectionKeys.OpenMarker, openXml);
        Assert.DoesNotContain(OpenDataProtectionKeys.OpenMarker, encryptedXml);

        var open = new DataProtectionKey { FriendlyName = "aberta", Xml = openXml };
        var encrypted = new DataProtectionKey { FriendlyName = "cifrada", Xml = encryptedXml };
        db.DataProtectionKeys.AddRange(open, encrypted);
        await db.SaveChangesAsync();
        return (open.Id, encrypted.Id);
    }

    // Gera uma chave de verdade e devolve o XML que o Data Protection gravaria na tabela
    private static string GenerateKeyXml(X509Certificate2? certificate)
    {
        var repository = new CapturingRepository();
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddDataProtection().SetApplicationName("AtelieMarylu");
        if (certificate is not null)
            builder.ProtectKeysWithCertificate(certificate);
        services.Configure<KeyManagementOptions>(o => o.XmlRepository = repository);
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("teste").Protect("x");
        return repository.Stored!.ToString(SaveOptions.DisableFormatting);
    }

    private sealed class CapturingRepository : IXmlRepository
    {
        public XElement? Stored { get; private set; }
        public IReadOnlyCollection<XElement> GetAllElements() => Stored is null ? [] : [Stored];
        public void StoreElement(XElement element, string friendlyName) => Stored = element;
    }
}
