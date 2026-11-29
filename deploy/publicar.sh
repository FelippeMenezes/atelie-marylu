#!/usr/bin/env bash
# Publica a versão nova da loja no servidor, na ordem certa, parando no primeiro erro (seção 4.3 do manual).
# Uso (na pasta do projeto, no servidor):
#   ./deploy/publicar.sh                  depois do merge na main
#   ./deploy/publicar.sh --mesma-versao   republica sem código novo (ex.: depois de mudar só o .env.producao)
#
# As etapas, e o que acontece se uma falhar:
#   1. backup do banco e das fotos (deploy/backup.sh)       -> a loja antiga continua no ar
#   2. git pull (só avança, nunca mistura)                  -> a loja antiga continua no ar
#   3. monta a imagem nova e confere a configuração         -> a loja antiga continua no ar
#      (--check-config, num container avulso: sem banco, sem workers, sem porta)
#   4. troca a loja (up -d); as migrations rodam aqui
#   5. espera o /health responder e procura erros no log
# Só a etapa 4 mexe no que está no ar. Por isso ela só roda depois de "Configuração OK." (AML-0048).
set -euo pipefail

cd "$(dirname "$0")/.."   # sempre na pasta da loja: rodado de outro lugar, o --env-file apontaria para o arquivo errado
ARQUIVO_ENV="${ARQUIVO_ENV:-.env.producao}"
COMPOSE=(docker compose -f docker-compose.prod.yml --env-file "$ARQUIVO_ENV")
ESPERA_HEALTH=120   # segundos; as migrations rodam antes de a loja responder

MESMA_VERSAO=false
case "${1:-}" in
    "") ;;
    --mesma-versao) MESMA_VERSAO=true ;;
    *) echo "Uso: ./deploy/publicar.sh [--mesma-versao]" >&2; exit 2 ;;
esac

if [ ! -f "$ARQUIVO_ENV" ]; then
    echo "ERRO: $ARQUIVO_ENV não existe em $(pwd)." >&2
    exit 1
fi

# Duas publicações ao mesmo tempo (ex.: dois terminais) trocariam a loja no meio uma da outra
exec 9> /tmp/atelie-marylu-publicar.lock
if ! flock -n 9; then
    echo "ERRO: já existe uma publicação em andamento." >&2
    exit 1
fi

# Em caso de erro, diz em que etapa parou e se a loja antiga ainda está no ar
ETAPA="início"
CODIGO_BAIXADO=false
LOJA_TROCADA=false
falhou() {
    echo >&2
    echo "ERRO na etapa: $ETAPA." >&2
    if [ "$LOJA_TROCADA" = false ] && [ "$CODIGO_BAIXADO" = true ]; then
        # O git pull já foi feito: rodar sem a opção pararia em "Nenhum código novo"
        echo "Nada foi trocado: a loja antiga continua no ar." >&2
        echo "O código novo já foi baixado. Depois de corrigir, rode: ./deploy/publicar.sh --mesma-versao" >&2
    elif [ "$LOJA_TROCADA" = false ]; then
        echo "Nada foi trocado: a loja antiga continua no ar. Corrija e rode de novo." >&2
    else
        echo "A loja nova já foi colocada no ar. Veja a seção 4.4 do manual (\"Quando algo dá errado\")." >&2
    fi
}
trap falhou ERR

INICIO="$(date -u +%Y-%m-%dT%H:%M:%SZ)"   # para olhar só o log desta publicação

ETAPA="1/5 backup"
echo "==> $ETAPA"
./deploy/backup.sh

ETAPA="2/5 código novo (git pull)"
echo "==> $ETAPA"
ANTES="$(git rev-parse HEAD)"
git pull --ff-only
if [ "$(git rev-parse HEAD)" = "$ANTES" ] && [ "$MESMA_VERSAO" = false ]; then
    echo "Nenhum código novo: o merge ainda não chegou ao GitHub, ou esta versão já está publicada." >&2
    echo "Para republicar a mesma versão (ex.: só mudou o $ARQUIVO_ENV), use: ./deploy/publicar.sh --mesma-versao" >&2
    false
fi
CODIGO_BAIXADO=true
git log --oneline -1

ETAPA="3/5 imagem nova e conferência da configuração"
echo "==> $ETAPA"
"${COMPOSE[@]}" run --build --rm --no-deps app --check-config

ETAPA="4/5 troca da loja"
echo "==> $ETAPA"
LOJA_TROCADA=true
"${COMPOSE[@]}" up -d

ETAPA="5/5 conferência da loja no ar"
echo "==> $ETAPA"
# Fala com o Caddy deste servidor (--resolve), sem depender do DNS: confere esta máquina, e não outra
DOMINIO="$(grep -E '^DOMINIO=' "$ARQUIVO_ENV" | cut -d= -f2- | tr -d "\"' ")"
for _ in $(seq 1 "$ESPERA_HEALTH"); do
    if curl -fsS --max-time 5 --resolve "$DOMINIO:443:127.0.0.1" "https://$DOMINIO/health" 2> /dev/null | grep -q Healthy; then
        SAUDAVEL=true
        break
    fi
    sleep 1
done
if [ "${SAUDAVEL:-false}" != true ]; then
    echo "A loja não respondeu \"Healthy\" em $ESPERA_HEALTH segundos." >&2
    "${COMPOSE[@]}" ps >&2
    "${COMPOSE[@]}" logs app --since "$INICIO" --tail 30 >&2
    false
fi

# O mesmo filtro do passo de conferência do manual: erros (JSON do Serilog) desde o início desta publicação
ERROS="$("${COMPOSE[@]}" logs app --since "$INICIO" 2>&1 | grep -iE '"(Error|Fatal)"' || true)"
if [ -n "$ERROS" ]; then
    echo "A loja está no ar, mas o log tem erros desde o início da publicação:" >&2
    echo "$ERROS" | tail -n 10 >&2
    false
fi

trap - ERR
echo
echo "Publicação concluída: a loja respondeu \"Healthy\" e o log não tem erros."
echo "Abra o site e teste o que mudou: login, carrinho e painel."
