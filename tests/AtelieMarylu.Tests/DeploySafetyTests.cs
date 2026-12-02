using AtelieMarylu.Infrastructure.Security;

namespace AtelieMarylu.Tests;

// Proteções do deploy que estão em arquivos que nenhum build confere (AML-0048). Desfazer qualquer uma não quebra
// nada na hora: só faz o próximo deploy com o .env errado derrubar a loja ou migrar o banco antes de cair.
public class DeploySafetyTests
{
    // Com ":?", o compose para ANTES de trocar o container e a loja antiga continua no ar. Com ":-", o valor vazio
    // passava, o container novo não subia e ficava reiniciando
    [Fact]
    public void Compose_refuses_to_deploy_without_the_contact_email()
    {
        var compose = File.ReadAllText(RepositoryPaths.FromRoot("docker-compose.prod.yml"));

        Assert.Contains("Store__ContactEmail: ${LOJA_EMAIL:?", compose);
    }

    // Sem o token, a loja cairia no pagamento simulado e não subiria (AML-0050): o compose barra antes da troca
    [Fact]
    public void Compose_refuses_to_deploy_without_the_pagbank_token()
    {
        var compose = File.ReadAllText(RepositoryPaths.FromRoot("docker-compose.prod.yml"));

        Assert.Contains("PagBank__Token: ${PAGBANK_TOKEN:?", compose);
    }

    // Sem o certificado, as chaves de login ficariam abertas no banco (AML-0051): o compose barra antes da troca.
    // O caminho dentro do container precisa ser o mesmo que a aplicação procura
    [Fact]
    public void Compose_refuses_to_deploy_without_the_key_protection_certificate()
    {
        var compose = File.ReadAllText(RepositoryPaths.FromRoot("docker-compose.prod.yml"));

        Assert.Contains("DataProtection__CertificatePassword: ${DATAPROTECTION_CERT_SENHA:?", compose);
        Assert.Contains("source: ${DATAPROTECTION_CERT_ARQUIVO:?", compose);
        Assert.Contains("DataProtection__CertificatePath: /app/segredos/dataprotection.pfx", compose);
        Assert.Contains("target: /app/segredos/dataprotection.pfx", compose);
        // Na sintaxe curta, um .pfx ausente vira um diretório de root no servidor, e a cópia do arquivo falha depois
        Assert.Contains("create_host_path: false", compose);
    }

    // O .pfx do servidor pertence ao uid da loja (AML-0051). Se a Dockerfile mudar o usuário sem mudar o resto, o
    // primeiro deploy para no --check-config; aqui, para no CI. O número fica escrito, e não $APP_UID da imagem
    [Fact]
    public void Container_user_matches_the_owner_the_certificate_needs()
    {
        var dockerfile = File.ReadAllText(RepositoryPaths.FromRoot("Dockerfile"));
        var uid = KeyProtectionCertificate.ContainerUserId;

        Assert.Contains($"\nUSER {uid}\n", dockerfile.ReplaceLineEndings("\n"));
        Assert.Contains($"chown -R {uid} /app/wwwroot/uploads", dockerfile);
        Assert.DoesNotContain("$APP_UID", dockerfile);
        Assert.Contains($"chown {uid}:{uid}", File.ReadAllText(RepositoryPaths.FromRoot(".env.producao.example")));
        Assert.Contains($"uid {uid}", File.ReadAllText(RepositoryPaths.FromRoot("docker-compose.prod.yml")));
    }

    // O deploy/publicar.sh só troca a loja depois de "Configuração OK.". Sem o set -e, um --check-config com erro
    // seguiria direto para o up -d; com a ordem invertida, a conferência chegaria tarde demais
    [Fact]
    public void Publish_script_only_swaps_the_store_after_the_configuration_check()
    {
        var path = RepositoryPaths.FromRoot("deploy", "publicar.sh");
        var script = File.ReadAllText(path);

        Assert.Contains("set -euo pipefail", script);
        var backup = script.IndexOf("./deploy/backup.sh", StringComparison.Ordinal);
        var check = script.IndexOf("run --build --rm --no-deps app --check-config", StringComparison.Ordinal);
        var swap = script.IndexOf("\"${COMPOSE[@]}\" up -d", StringComparison.Ordinal);
        Assert.True(backup >= 0 && check >= 0 && swap >= 0, "deploy/publicar.sh mudou: atualize este teste");
        Assert.True(backup < check && check < swap, "a ordem precisa ser backup, conferência e só então a troca da loja");

        // O Git guarda a permissão de execução: sem ela, "./deploy/publicar.sh" falha no servidor
        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute), "deploy/publicar.sh precisa ser executável (chmod +x)");
    }

    // A configuração é conferida antes das migrations: senão, um valor errado migrava o banco de produção e só
    // depois derrubava a loja (e, com migration no meio, voltar o código não basta)
    [Fact]
    public void Program_checks_the_configuration_before_touching_the_database()
    {
        var program = File.ReadAllText(Path.Join(RepositoryPaths.WebProject, "Program.cs"));

        var preflight = program.IndexOf("args.Contains(ConfigurationCheckExtensions.Flag)", StringComparison.Ordinal);
        var check = program.IndexOf("app.EnsureValidConfigurationAsync()", StringComparison.Ordinal);
        var migrations = program.IndexOf("DatabaseSeeder.RunAsync", StringComparison.Ordinal);

        Assert.True(preflight >= 0 && check >= 0 && migrations >= 0, "Program.cs mudou: atualize este teste");
        Assert.True(preflight < migrations, "o --check-config precisa sair antes das migrations");
        Assert.True(check < migrations, "a configuração precisa ser conferida antes das migrations");
    }
}
