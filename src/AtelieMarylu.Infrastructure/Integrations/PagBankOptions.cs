namespace AtelieMarylu.Infrastructure.Integrations;

// Configurações do PagBank (seção "PagBank"). Em desenvolvimento ficam no user-secrets;
// em produção, no .env (PAGBANK_*). Sem token e endereço público, a loja usa o gateway simulado, que só vale em
// Development: fora dele, a loja não sobe (AML-0050), porque aceitaria pedidos que nunca poderiam ser pagos.
public class PagBankOptions
{
    public const string SectionName = "PagBank";

    // Token da conta. Como gerar: https://developer.pagbank.com.br/docs/token-de-autenticacao
    // (o caminho de produção que vale hoje está no .env.producao.example: o menu do PagBank muda, e a documentação demora).
    public string Token { get; set; } = "";

    // true = ambiente de testes (sandbox.api.pagseguro.com). Só vira false em produção, depois da homologação.
    public bool Sandbox { get; set; } = true;

    // Endereço público da loja, sem barra no fim (ex.: https://www.ateliemarylu.com.br). O PagBank devolve
    // a cliente para cá e manda os avisos de pagamento para cá. Em desenvolvimento, o endereço do túnel.
    public string PublicBaseUrl { get; set; } = "";

    // Homologação: grava as chamadas e respostas (mascaradas) em arquivos .json. Ligar só enquanto gera os cenários.
    public bool LogTraffic { get; set; }

    // Onde gravar. Vazio = pasta "pagbank-homologacao" dentro da pasta temporária do sistema (no container, /tmp),
    // que o usuário sem privilégios da loja consegue escrever.
    public string TrafficLogDirectory { get; set; } = "";

    public bool IsActive => !string.IsNullOrWhiteSpace(Token) && !string.IsNullOrWhiteSpace(PublicBaseUrl);

    public Uri ApiBaseUrl => new(Sandbox ? "https://sandbox.api.pagseguro.com/" : "https://api.pagseguro.com/");
}
