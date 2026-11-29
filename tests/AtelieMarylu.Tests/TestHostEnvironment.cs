using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace AtelieMarylu.Tests;

// Ambiente falso para os testes que montam o registro de serviços (validações que dependem de Development/Production)
internal sealed class TestHostEnvironment(string name) : IHostEnvironment
{
    public string EnvironmentName { get; set; } = name;
    public string ApplicationName { get; set; } = "AtelieMarylu.Tests";
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
