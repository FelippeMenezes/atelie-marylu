namespace AtelieMarylu.Tests;

// Caminhos do repositório para os testes que conferem arquivos que o build não olha: Caddyfile, compose, Program.cs,
// wwwroot, .resx e páginas. Antes, cada teste repetia a mesma busca (AML-0048).
internal static class RepositoryPaths
{
    // A pasta do AtelieMarylu.slnx, procurada subindo a partir de onde os testes rodam (bin/Debug/net10.0)
    public static readonly string Root = FindRoot();

    public static readonly string WebProject = FromRoot("src", "AtelieMarylu.Web");

    // Path.Join, e não Path.Combine: com uma parte absoluta (ex.: "/deploy"), o Combine descartaria a raiz em silêncio
    // e o teste leria um arquivo fora do repositório
    public static string FromRoot(params string[] parts) => Path.Join([Root, .. parts]);

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Join(folder.FullName, "AtelieMarylu.slnx")))
            folder = folder.Parent;
        return folder?.FullName
            ?? throw new InvalidOperationException($"AtelieMarylu.slnx não foi encontrado acima de {AppContext.BaseDirectory}.");
    }
}
