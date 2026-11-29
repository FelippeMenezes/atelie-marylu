// Efeito das tesourinhas nas caixas de frete (ShippingCalculator e Checkout), usado pelo componente
// ScissorsLayer via JS interop (import dinâmico). Recebe a camada das tesouras; a caixa é o ancestral
// com a classe shipping-quote.
// Fluxo: snapshot(camada) antes de trocar a cotação (guarda uma cópia da antiga) e reveal(camada) depois
// de renderizar a nova. As tesouras caem só dentro da caixa, cortando, e a cotação nova aparece de cima
// para baixo conforme elas passam, enquanto a cópia da antiga é "cortada". Sem lista nova (erro, CEP
// trocado), reveal só limpa a camada: quem usa o componente chama reveal sempre que a cotação muda.
// Tudo é decorativo: a cotação já está na tela antes do efeito, então uma falha aqui não esconde nada.
//
// As tesouras são desenhadas num <canvas> só, quadro a quadro. Com uma <div> por tesoura, o navegador
// criava mais de cem camadas, cada uma recortada pelo canto arredondado da caixa, e a animação engasgava.

const DURATION = Math.round(1300 / 0.75); // queda 25% mais lenta que a de 1,3 s (velocidade × 0,75)
// 50 no total, na proporção de 2 nas cores do site para 1 variada
const SITE_COUNT = 33;
const EXTRA_COUNT = 17;
const SITE_COLORS = ['--magenta', '--marca', '--rosa', '--marca-escura', '--lilas'];
const EXTRA_COLORS = ['--scissor-mustard', '--scissor-mint', '--scissor-sky', '--scissor-coral', '--scissor-violet'];

// Sorteios de cada tesoura, em fração de DURATION (largada e duração da queda) e em px (tamanho).
// A sincronia da revelação usa as médias deles: mudar um sorteio já ajusta a revelação.
const MAX_DELAY = 0.18;
const MIN_FALL = 0.88;
const MIN_SIZE = 16;
const MAX_SIZE = 30;
const MEAN_DELAY = MAX_DELAY / 2;
const MEAN_FALL = (MIN_FALL + 1) / 2;
const MEAN_SIZE = (MIN_SIZE + MAX_SIZE) / 2;
const EDGE = 6; // folga para a tesoura começar e terminar fora da caixa

// Desenho no mesmo sistema de 24 × 24 do SVG original, com o parafuso em (12, 14)
const LOOP_A = { x: 6.5, y: 5.5 };
const LOOP_B = { x: 17.5, y: 5.5 };
const BLADE_A = [[8.6, 8.2], [17, 22]];
const BLADE_B = [[15.4, 8.2], [7, 22]];
const PIVOT = { x: 12, y: 14 };

const random = (min, max) => min + Math.random() * (max - min);
const listOf = (box) => box.querySelector('[data-quote-results]');
// A caixa é o ancestral com .shipping-quote (o contrato do ScissorsLayer), e não só o pai direto
const boxOf = (layer) => layer?.closest('.shipping-quote');

// Cada camada tem no máximo uma queda em andamento. Sem isso, a limpeza de uma queda anterior disparava
// no meio da seguinte (cotação nova logo depois da outra) e apagava as tesouras e a cópia da cotação antiga.
const runs = new WeakMap();

function stopRun(layer) {
    const run = runs.get(layer);
    if (!run) return;
    cancelAnimationFrame(run.frame);
    clearTimeout(run.timer);
    run.canvas?.remove();
    runs.delete(layer);
}

function clearLayer(layer) {
    stopRun(layer);
    layer.replaceChildren();
}

// Guarda uma cópia da cotação atual por cima dela, na camada das tesouras (que o Blazor renderiza vazia
// e nunca mexe, então o JS pode pôr elementos ali sem atrapalhar a comparação do Blazor)
export function snapshot(layer) {
    const box = boxOf(layer);
    if (!box) return;
    clearLayer(layer);
    const list = listOf(box);
    if (!list) return;

    list.getAnimations().forEach((a) => a.cancel());
    const ghost = list.cloneNode(true);
    ghost.removeAttribute('data-quote-results');
    // A cópia é só imagem: sem id repetido, sem name (um rádio marcado com o mesmo name desmarcaria o
    // verdadeiro) e fora do foco e do leitor de tela. O disabled cobre navegadores sem suporte a inert.
    ghost.querySelectorAll('[id]').forEach((el) => el.removeAttribute('id'));
    ghost.querySelectorAll('[name]').forEach((el) => el.removeAttribute('name'));
    ghost.querySelectorAll('label[for]').forEach((el) => el.removeAttribute('for'));
    ghost.querySelectorAll('input, button, select, textarea').forEach((el) => { el.disabled = true; });
    ghost.inert = true;
    ghost.classList.add('scissors-ghost');
    ghost.style.top = `${list.offsetTop}px`;
    ghost.style.left = `${list.offsetLeft}px`;
    ghost.style.width = `${list.offsetWidth}px`;
    layer.appendChild(ghost);
}

export function reveal(layer) {
    const box = boxOf(layer);
    if (!box) return;
    const list = listOf(box);
    const ghost = layer.querySelector('.scissors-ghost');
    // Para a queda anterior (a cópia atual fica: é ela que será cortada)
    stopRun(layer);
    if (!list) { clearLayer(layer); return; }

    // Quem pediu menos movimento no sistema vê só uma troca curta, sem tesouras
    if (matchMedia('(prefers-reduced-motion: reduce)').matches) {
        list.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 200 });
        clearLayer(layer);
        return;
    }

    const run = { frame: 0, timer: 0, canvas: null };
    runs.set(layer, run);
    dropScissors(box, layer, run);

    // A frente das tesouras desce pela caixa: a troca começa quando ela chega no topo das listas
    // e termina quando passa do fim delas
    const height = box.clientHeight;
    const top = Math.min(list.offsetTop, ghost?.offsetTop ?? Infinity);
    const bottom = Math.max(list.offsetTop + list.offsetHeight, ghost ? ghost.offsetTop + ghost.offsetHeight : 0);
    const margin = MEAN_SIZE + EDGE;
    const when = (y) => DURATION * (MEAN_DELAY + MEAN_FALL * (y + margin) / (height + 2 * margin));
    const start = when(top);
    const timing = { delay: start, duration: Math.max(when(bottom) - start, 120), easing: 'linear', fill: 'both' };

    const entering = list.animate([{ clipPath: 'inset(0 0 100% 0)' }, { clipPath: 'inset(0 0 0% 0)' }], timing);
    ghost?.animate([{ clipPath: 'inset(0% 0 0 0)' }, { clipPath: 'inset(100% 0 0 0)' }], timing);

    entering.finished.then(() => entering.cancel(), () => { /* cancelada por um novo cálculo */ });
    // Rede de segurança: o desenho para sozinho no fim, mas a camada é limpa mesmo se a aba ficar em segundo plano
    run.timer = setTimeout(() => clearLayer(layer), DURATION * 1.35);
}

// Cores do site + variadas, embaralhadas para as variadas não caírem todas juntas
function shuffledColors(layer) {
    const style = getComputedStyle(layer);
    const resolve = (name) => style.getPropertyValue(name).trim() || '#b8408a';
    const colors = [
        ...Array.from({ length: SITE_COUNT }, (_, i) => resolve(SITE_COLORS[i % SITE_COLORS.length])),
        ...Array.from({ length: EXTRA_COUNT }, (_, i) => resolve(EXTRA_COLORS[i % EXTRA_COLORS.length])),
    ];
    for (let i = colors.length - 1; i > 0; i--) {
        const j = Math.floor(Math.random() * (i + 1));
        [colors[i], colors[j]] = [colors[j], colors[i]];
    }
    return { colors, outline: resolve('--scissor-outline') };
}

// Corte: abre bem (-12°), fecha rápido até as lâminas se encontrarem (30°), segura e abre devagar.
// Mesmo ritmo das keyframes da versão em CSS: 0–40% fechando, 40–50% fechada, 50–100% abrindo.
const OPEN = -12;
const CLOSED = 30;
const ease = (t) => (t < 0.5 ? 2 * t * t : 1 - 2 * (1 - t) * (1 - t));
function cutAngle(u) {
    if (u < 0.4) return OPEN + (CLOSED - OPEN) * ease(u / 0.4);
    if (u < 0.5) return CLOSED;
    return CLOSED + (OPEN - CLOSED) * ease((u - 0.5) / 0.5);
}

function drawBlade(ctx, loop, blade, angle, color, outline) {
    ctx.save();
    ctx.translate(PIVOT.x, PIVOT.y);
    ctx.rotate(angle * Math.PI / 180);
    ctx.translate(-PIVOT.x, -PIVOT.y);
    // Contorno escuro e mais grosso primeiro, a cor por cima: como um desenho que começa pelas linhas
    for (const [stroke, loopWidth, bladeWidth] of [[outline, 3.8, 4.2], [color, 2.2, 2.6]]) {
        ctx.strokeStyle = stroke;
        ctx.lineWidth = loopWidth;
        ctx.beginPath();
        ctx.arc(loop.x, loop.y, 3.3, 0, Math.PI * 2);
        ctx.stroke();
        ctx.lineWidth = bladeWidth;
        ctx.beginPath();
        ctx.moveTo(...blade[0]);
        ctx.lineTo(...blade[1]);
        ctx.stroke();
    }
    ctx.restore();
}

function dropScissors(box, layer, run) {
    const width = box.clientWidth;
    const height = box.clientHeight;
    const ratio = Math.min(window.devicePixelRatio || 1, 2);
    const canvas = document.createElement('canvas');
    canvas.className = 'scissors-canvas';
    canvas.width = Math.round(width * ratio);
    canvas.height = Math.round(height * ratio);
    layer.appendChild(canvas);
    run.canvas = canvas;

    const ctx = canvas.getContext('2d');
    if (!ctx) return;
    ctx.lineCap = 'round';

    const { colors, outline } = shuffledColors(layer);
    const count = colors.length;
    const scissors = colors.map((color, i) => {
        const size = random(MIN_SIZE, MAX_SIZE);
        return {
            color,
            size,
            // Espalha pela largura em faixas, com um pouco de sorteio, para não amontoar
            x: ((i + random(0.1, 0.9)) / count) * (width - size),
            fall: DURATION * random(MIN_FALL, 1),
            delay: DURATION * random(0, MAX_DELAY),
            tilt: random(-30, 30) * Math.PI / 180, // inclinação fixa: caem sem balançar
            cut: random(260, 380),                 // cada uma corta no seu ritmo...
            phase: random(0, 380),                 // ...e começa num ponto diferente do ciclo
        };
    });
    const end = Math.max(...scissors.map((s) => s.delay + s.fall));

    let startTime;
    const frame = (now) => {
        startTime ??= now;
        const t = now - startTime;
        ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
        ctx.clearRect(0, 0, width, height);

        for (const s of scissors) {
            if (t < s.delay) continue;
            const progress = Math.min((t - s.delay) / s.fall, 1);
            const y = -s.size - EDGE + progress * (height + s.size + 2 * EDGE);
            const angle = cutAngle(((t + s.phase) % s.cut) / s.cut);

            ctx.save();
            ctx.translate(s.x + s.size / 2, y + s.size / 2);
            ctx.rotate(s.tilt);
            ctx.scale(s.size / 24, s.size / 24);
            ctx.translate(-12, -12);
            drawBlade(ctx, LOOP_A, BLADE_A, angle, s.color, outline);
            drawBlade(ctx, LOOP_B, BLADE_B, -angle, s.color, outline);
            ctx.fillStyle = outline;
            ctx.beginPath();
            ctx.arc(PIVOT.x, PIVOT.y, 1.2, 0, Math.PI * 2);
            ctx.fill();
            ctx.restore();
        }

        if (t < end) {
            run.frame = requestAnimationFrame(frame);
        } else {
            canvas.remove();
            run.canvas = null;
        }
    };
    run.frame = requestAnimationFrame(frame);
}
