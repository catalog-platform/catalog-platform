import { describe, expect, it } from "vitest";
import { siteConfigSchema } from "@/site-config/schema";
import { publishErrors, validateSiteConfig } from "@/site-config/validate";
import { whatsappLink } from "@/site-config/format";
import {
  buildOrderMessage,
  clampQuantity,
  emptyOrderState,
  firstErrorField,
  formatOrderDate,
  minOrderDate,
  orderTotals,
  orderableProducts,
  parseDateInput,
  pluralUnits,
  validateOrder,
  normalizeOrderState,
  parseCep,
  formatAddress,
  availableTimeSlots,
  timeSlotsFor,
  waLinkTooLong,
  WA_LINK_MAX,
  WA_TOO_LONG_TEXT,
  type OrderState,
} from "@/site-config/order";
import { caixaInput, legacyTenantA, tenantA, tenantC } from "./fixtures";

const NOW = new Date(2026, 10, 13, 10, 0); // 13/11/2026 10:00 local (sexta)

function cfg(order: Record<string, unknown> = {}) {
  const input = caixaInput();
  return siteConfigSchema.parse({ ...input, order: { ...input.order, ...order } });
}
const state = (over: Partial<OrderState> = {}): OrderState => ({ ...emptyOrderState(), ...over });

describe("datas sem bug de fuso", () => {
  it("formata dia da semana e dd/MM", () => {
    expect(formatOrderDate("2026-11-20")).toBe("sex, 20/11");
    expect(formatOrderDate("2026-01-01")).toBe("qui, 01/01");
    expect(formatOrderDate("2026-11-22")).toBe("dom, 22/11");
  });
  it("rejeita datas inexistentes", () => {
    expect(parseDateInput("2026-02-30")).toBeNull();
    expect(formatOrderDate("")).toBe("");
    expect(formatOrderDate("20/11/2026")).toBe("");
  });
  it("min do input date usa o relógio local mais a antecedência", () => {
    expect(minOrderDate(cfg(), NOW)).toBe("2026-11-13");
    expect(minOrderDate(cfg({ minLeadHours: 48 }), NOW)).toBe("2026-11-15");
    // 23:30 + 24 h = 14/11 23:30: nesse dia não sobra horário, então a primeira data é 15/11.
    expect(minOrderDate(cfg({ minLeadHours: 24 }), new Date(2026, 10, 13, 23, 30))).toBe("2026-11-15");
  });
});

describe("buildOrderMessage", () => {
  const full = (c = cfg({ fulfillmentOptions: [{ key: "retirada", label: "Retirada" }, { key: "entrega", label: "Entrega" }] })) => ({
    c,
    s: state({
      date: "2026-11-20",
      time: "15:00",
      fulfillment: "entrega",
      quantities: { "trad-1": 6, "esp-2": 1 },
      name: "  Ana   Souza ",
      notes: "Sem\ncebola",
    }),
  });

  it("monta a mensagem padrão completa", () => {
    const { c, s } = full();
    expect(buildOrderMessage(c, s)).toBe(
      [
        "Olá! Quero encomendar na Forneria Gama Teste:",
        "6 × Produto trad 1 Gama",
        "1 × Produto esp 2 Gama",
        "Para o dia sex, 20/11 às 15:00",
        "Como receber: Entrega",
        "Nome: Ana Souza",
        "Obs.: Sem cebola",
        "Total estimado: R$ 40,08",
        "Pode confirmar a disponibilidade?",
      ].join("\n"),
    );
  });
  it("omite linhas vazias e não quebra a frase de data", () => {
    const c = cfg();
    expect(buildOrderMessage(c, state({ quantities: { "trad-1": 2 } }))).toBe(
      "Olá! Quero encomendar na Forneria Gama Teste:\n2 × Produto trad 1 Gama\nTotal estimado: R$ 10,02\nPode confirmar a disponibilidade?",
    );
    expect(buildOrderMessage(c, state({ date: "2026-11-20", quantities: { "trad-1": 1 } }))).toContain("\nPara o dia sex, 20/11\n");
    expect(buildOrderMessage(c, state({ time: "09:30", quantities: { "trad-1": 1 } }))).toContain("\nPara as 09:30\n");
  });
  it("usa template configurável e ignora linhas sem dados", () => {
    const c = cfg({ messageTemplate: "Pedido {marca}\n{itens}\nQuando: {data} / {hora}\nCliente: {nome}\nEntrega: {entrega}" });
    const out = buildOrderMessage(c, state({ date: "2026-11-20", time: "08:00", quantities: { "trad-1": 3 } }));
    expect(out).toBe("Pedido Forneria Gama Teste\n3 × Produto trad 1 Gama\nQuando: sex, 20/11 / 08:00");
  });
  it("ignora produtos fora do cardápio, quantidades inválidas e limita a 999", () => {
    const c = cfg();
    const out = buildOrderMessage(c, state({ quantities: { "rascunho-gama": 5, inexistente: 2, "trad-1": 5000, "trad-2": -3 } }));
    expect(out).toContain("999 × Produto trad 1 Gama");
    expect(out).not.toContain("Rascunho");
    expect(out).not.toContain("trad 2");
  });
  it("sem preço em algum item, não mostra total", () => {
    const input = caixaInput();
    input.products![0]!.priceCents = null;
    const c = siteConfigSchema.parse(input);
    const out = buildOrderMessage(c, state({ quantities: { "trad-1": 1, "trad-2": 1 } }));
    expect(out).not.toContain("Total estimado");
    expect(orderTotals(c, state({ quantities: { "trad-1": 1 } })).totalCents).toBeNull();
  });
  it("totais e plural", () => {
    const c = cfg();
    expect(orderTotals(c, state({ quantities: { "trad-1": 6, "esp-2": 1 } }))).toMatchObject({ units: 7, totalCents: 4008, example: false, needsConsult: false, partialCents: null, unpricedCount: 0 });
    expect(orderTotals(c, state())).toMatchObject({ units: 0, totalCents: null, example: false, needsConsult: false });
    expect(pluralUnits(c, 1)).toBe("1 empada");
    expect(pluralUnits(c, 12)).toBe("12 empadas");
    expect(clampQuantity(Number.NaN)).toBe(0);
    expect(clampQuantity(3.9)).toBe(3);
  });
  it("é pura: não altera o estado", () => {
    const { c, s } = full();
    const before = JSON.stringify(s);
    buildOrderMessage(c, s);
    expect(JSON.stringify(s)).toBe(before);
  });
  it("produtos do montador: só PUBLISHED em categorias ativas", () => {
    expect(orderableProducts(tenantC()).map((p) => p.key)).not.toContain("rascunho-gama");
    expect(orderableProducts(tenantC())).toHaveLength(8);
  });
});

describe("link do WhatsApp com caracteres especiais", () => {
  it("codifica acentos, quebras de linha, & # ? % e emoji", () => {
    const msg = "Olá! 2 × Pão & Queijo #1?\n100% ok 😀";
    const link = whatsappLink("5511922223333", msg);
    expect(link.startsWith("https://wa.me/5511922223333?text=")).toBe(true);
    expect(link).not.toMatch(/[\s&#](?!.*text=)/);
    const text = link.split("?text=")[1]!;
    expect(text).not.toMatch(/[ \n&#?%](?![0-9A-F]{2})/);
    expect(decodeURIComponent(text)).toBe(msg);
  });
});

describe("validateOrder", () => {
  const ok = state({ date: "2026-11-20", time: "15:00", fulfillment: "retirada", quantities: { "trad-1": 1 } });
  const withFulfillment = () => cfg({ fulfillmentOptions: [{ key: "retirada", label: "Retirada" }] });

  it("pedido completo é válido", () => {
    expect(validateOrder(withFulfillment(), ok, NOW)).toEqual({});
  });
  it("mensagens em pt-BR para campos vazios, na ordem dos campos", () => {
    const errs = validateOrder(withFulfillment(), state(), NOW);
    expect(errs).toEqual({
      date: "Escolha a data.",
      time: "Escolha o horário.",
      fulfillment: "Escolha retirada ou entrega.",
      items: "Escolha ao menos uma empada.",
    });
    expect(firstErrorField(errs)).toBe("date");
    expect(firstErrorField({})).toBeNull();
  });
  it("sem opções de entrega configuradas, não exige", () => {
    expect(validateOrder(cfg(), { ...ok, fulfillment: "" }, NOW).fulfillment).toBeUndefined();
  });
  it("data passada, antecedência e dias bloqueados", () => {
    expect(validateOrder(cfg(), { ...ok, date: "2026-11-12" }, NOW).date).toMatch(/já passou/);
    expect(validateOrder(cfg(), { ...ok, date: "2026-11-13" }, NOW).date).toBeUndefined();
    expect(validateOrder(cfg({ minLeadHours: 48 }), { ...ok, date: "2026-11-14" }, NOW).date).toMatch(/48 h de antecedência/);
    expect(validateOrder(cfg({ blockedWeekdays: [0] }), { ...ok, date: "2026-11-22" }, NOW).date).toMatch(/domingo/);
    expect(validateOrder(cfg({ minLeadHours: 24 }), { ...ok, date: "2026-11-14", time: "09:00" }, NOW).time).toMatch(/antecedência/);
    expect(validateOrder(cfg({ minLeadHours: 24 }), { ...ok, date: "2026-11-14", time: "11:00" }, NOW).time).toBeUndefined();
  });
  it("segunda e quinta bloqueadas (Lena): a data sugerida pula esses dias e o erro é o do dia, não o da antecedência", () => {
    const lena = cfg({ blockedWeekdays: [1, 4] });
    const DOM = new Date(2026, 10, 15, 10, 0); // domingo 15/11/2026
    expect(minOrderDate(lena, NOW)).toBe("2026-11-13"); // sexta: não bloqueada
    expect(minOrderDate(lena, DOM)).toBe("2026-11-15"); // domingo: não bloqueado
    expect(minOrderDate(lena, new Date(2026, 10, 16, 10, 0))).toBe("2026-11-17"); // segunda -> terça
    expect(minOrderDate(lena, new Date(2026, 10, 19, 10, 0))).toBe("2026-11-20"); // quinta -> sexta
    expect(validateOrder(lena, { ...ok, date: "2026-11-16" }, DOM).date).toMatch(/segunda-feira/); // 16/11 segunda
    expect(validateOrder(lena, { ...ok, date: "2026-11-19" }, DOM).date).toMatch(/quinta-feira/);
    expect(validateOrder(lena, { ...ok, date: "2026-11-17" }, DOM).date).toBeUndefined(); // terça
  });
  it("horário precisa estar na lista quando há timeSlots", () => {
    const c = cfg({ timeSlots: ["09:00", "15:00"] });
    expect(validateOrder(c, { ...ok, time: "10:00" }, NOW).time).toMatch(/lista/);
    expect(validateOrder(c, ok, NOW).time).toBeUndefined();
  });
  it("limites de nome e observações (280)", () => {
    expect(validateOrder(cfg(), { ...ok, notes: "x".repeat(281) }, NOW).notes).toMatch(/280/);
    expect(validateOrder(cfg(), { ...ok, notes: "x".repeat(280) }, NOW).notes).toBeUndefined();
  });
});

describe("schema retrocompatível (schemaVersion 1)", () => {
  it("config antiga ganha defaults do montador", () => {
    const c = tenantA();
    expect(c.schemaVersion).toBe(1);
    expect(c.order.minLeadHours).toBe(0);
    expect(c.order.blockedWeekdays).toEqual([]);
    expect(c.order.timeSlots).toEqual([]);
    expect(c.order.fulfillmentOptions).toEqual([]);
    expect(c.order.messageTemplate).toBeNull();
    expect(c.order.unitNoun.plural).toBe("empadas");
    expect("home" in c).toBe(false); // o bloco "Para começar" saiu da home: campo antigo é ignorado
    expect(c.seo.pages).toEqual({ cardapio: null, encomendar: null, contato: null });
    expect(buildOrderMessage(c, state({ quantities: { "item-1": 2 } }))).toContain("2 × Item Alfa Um");
  });
  it("valida marcadores, horários e chaves", () => {
    const bad = (extra: Record<string, unknown>, home?: Record<string, unknown>) =>
      validateSiteConfig({ ...caixaInput(), order: { ...caixaInput().order, ...extra }, ...(home ? { home } : {}) });
    expect(bad({ messageTemplate: "Oi {nada}" })).toMatchObject({ ok: false });
    expect(bad({ timeSlots: ["25:00"] })).toMatchObject({ ok: false });
    expect(bad({ timeSlots: ["09:00", "09:00"] })).toMatchObject({ ok: false });
    expect(bad({ fulfillmentOptions: [{ key: "a", label: "A" }, { key: "a", label: "B" }] })).toMatchObject({ ok: false });
    // configs antigas com "home.highlightKeys" (mesmo inexistentes) seguem válidas: o campo é ignorado
    expect(bad({}, { highlightKeys: ["nao-existe"] })).toMatchObject({ ok: true });
    expect(bad({ blockedWeekdays: [7] })).toMatchObject({ ok: false });
    expect(bad({ messageTemplate: "{marca}: {itens}" })).toMatchObject({ ok: true });
  });
  it("publishErrors continua bloqueando demo, não publicável e placeholders", () => {
    const c = tenantC();
    expect(publishErrors(c).some((e) => e.includes("isDemo"))).toBe(false);
    const demo = { ...c, isDemo: true, publishable: false };
    const errs = publishErrors(demo);
    expect(errs.some((e) => e.includes("isDemo=true"))).toBe(true);
    expect(errs.some((e) => e.includes("publishable=false"))).toBe(true);
    const ph = siteConfigSchema.parse({ ...caixaInput(), order: { ...caixaInput().order, messageTemplate: "[PENDENTE] {itens}" } });
    expect(publishErrors(ph).some((e) => e.includes("placeholders"))).toBe(true);
  });
  it("legacy continua parseando sem os campos novos", () => {
    expect(siteConfigSchema.safeParse(legacyTenantA()).success).toBe(true);
  });
});

describe("mensagem: rótulo de exemplo fica fora do texto", () => {
  it("usa messageLabel na mensagem e label só na tela", () => {
    const c = cfg({
      fulfillmentOptions: [{ key: "retirada", label: "Retirada (opção de exemplo)", messageLabel: "Retirada" }],
    });
    const out = buildOrderMessage(c, state({ fulfillment: "retirada", quantities: { "trad-1": 1 } }));
    expect(out).toContain("\nComo receber: Retirada\n");
    expect(out).not.toContain("exemplo");
  });
  it("sem messageLabel, usa o label", () => {
    const c = cfg({ fulfillmentOptions: [{ key: "entrega", label: "Entrega" }] });
    expect(buildOrderMessage(c, state({ fulfillment: "entrega", quantities: { "trad-1": 1 } }))).toContain("Como receber: Entrega");
  });
});

describe("tamanho do link wa.me com cardápio grande", () => {
  function big(count: number) {
    const input = caixaInput();
    input.products = Array.from({ length: count }, (_, i) => ({
      key: `item-${i}`,
      name: `Empada especial de camarão com catupiry e azeitona número ${i + 1}`,
      slug: `item-${i}`,
      description: null,
      priceCents: 1000 + i,
      unitLabel: "unidade",
      imageUrl: null,
      fillingColor: null,
      categoryKeys: ["trad"],
      status: "PUBLISHED" as const,
      availabilityMode: "MadeToOrder" as const,
      trackStock: false,
    }));
    return siteConfigSchema.parse(input);
  }
  const link = (c: ReturnType<typeof big>, n: number, notes = "") => {
    const q = Object.fromEntries(c.products.map((p) => [p.key, n]));
    return whatsappLink("5511922223333", buildOrderMessage(c, state({ date: "2026-11-20", time: "15:00", quantities: q, notes })));
  };

  it("45 itens com nomes longos passam do limite; poucos itens não", () => {
    const c = big(45);
    const long = link(c, 12);
    console.log(`[wa.me] 45 itens com nomes longos: ${long.length} caracteres (limite ${WA_LINK_MAX}); 3 itens: ${link(big(3), 12).length}`);
    expect(waLinkTooLong(long)).toBe(true);
    expect(long.length).toBeGreaterThan(WA_LINK_MAX);
    expect(waLinkTooLong(link(big(3), 12))).toBe(false);
    expect(WA_TOO_LONG_TEXT).toBe("Pedido muito grande, use Copiar mensagem.");
  });
  it("a mensagem em si continua completa (copiar funciona sempre)", () => {
    const c = big(45);
    const q = Object.fromEntries(c.products.map((p) => [p.key, 1]));
    const msg = buildOrderMessage(c, state({ quantities: q }));
    expect(msg.split("\n").filter((l) => l.startsWith("1 × ")).length).toBe(45);
  });
});

describe("virada de dia e fusos (rode também com TZ=UTC e TZ=Pacific/Auckland)", () => {
  it("23:30 com antecedência de 1 h já é o dia seguinte, em qualquer fuso", () => {
    const now = new Date(2026, 10, 13, 23, 30);
    expect(minOrderDate(cfg({ minLeadHours: 1 }), now)).toBe("2026-11-14");
    // sem antecedência, mas depois das 20:00 já não há horário hoje: avança para amanhã
    expect(minOrderDate(cfg({ minLeadHours: 0 }), now)).toBe("2026-11-14");
    expect(minOrderDate(cfg({ minLeadHours: 0 }), new Date(2026, 10, 13, 19, 50))).toBe("2026-11-13");
  });
  it("a data escolhida é a data de calendário: 20/11 é sexta em qualquer fuso", () => {
    expect(formatOrderDate("2026-11-20")).toBe("sex, 20/11");
    const c = cfg();
    const out = buildOrderMessage(c, state({ date: "2026-11-20", time: "00:00", quantities: { "trad-1": 1 } }));
    expect(out).toContain("Para o dia sex, 20/11 às 00:00");
  });
  it("antecedência considera data e hora locais", () => {
    const c = cfg({ minLeadHours: 24 });
    const now = new Date(2026, 10, 13, 10, 0);
    // 14/11 às 09:00 está antes de agora + 24 h (14/11 10:00), embora a data 14/11 seja aceita
    const ok = state({ date: "2026-11-14", time: "09:00", quantities: { "trad-1": 1 } });
    expect(validateOrder(c, ok, now).time).toMatch(/24 h/);
    expect(validateOrder(c, { ...ok, time: "10:30" }, now).time).toBeUndefined();
    // 23:58: 14/11 inteiro fica antes de agora + 24 h, então a data nem é aceita
    expect(validateOrder(c, { ...ok, time: "15:00" }, new Date(2026, 10, 13, 23, 58)).date).toMatch(/24 h de antecedência/);
  });
});

describe("horários de 30 em 30 minutos", () => {
  it("gera 08:00 a 20:00 inclusive, de 30 em 30, por padrão", () => {
    const slots = timeSlotsFor(cfg());
    expect(slots).toHaveLength(25);
    expect(slots[0]).toBe("08:00");
    expect(slots[1]).toBe("08:30");
    expect(slots.at(-1)).toBe("20:00");
  });
  it("respeita intervalo e passo configurados", () => {
    expect(timeSlotsFor(cfg({ timeRange: { start: "09:00", end: "11:00" }, timeStepMinutes: 60 }))).toEqual(["09:00", "10:00", "11:00"]);
    expect(timeSlotsFor(cfg({ timeRange: { start: "09:00", end: "10:00" }, timeStepMinutes: 20 }))).toEqual(["09:00", "09:20", "09:40", "10:00"]);
    // fim que não cai no passo: último slot é o último que cabe
    expect(timeSlotsFor(cfg({ timeRange: { start: "09:00", end: "10:10" }, timeStepMinutes: 30 }))).toEqual(["09:00", "09:30", "10:00"]);
  });
  it("timeSlots configurado tem prioridade", () => {
    expect(timeSlotsFor(cfg({ timeSlots: ["10:15", "16:45"] }))).toEqual(["10:15", "16:45"]);
  });
  it("hoje some quem já passou; amanhã mantém todos", () => {
    const c = cfg();
    const now = new Date(2026, 10, 13, 10, 10);
    const hoje = availableTimeSlots(c, "2026-11-13", now);
    expect(hoje[0]).toBe("10:30");
    expect(hoje).not.toContain("10:00");
    expect(availableTimeSlots(c, "2026-11-14", now)).toHaveLength(25);
    expect(availableTimeSlots(c, "", now)).toHaveLength(25);
    expect(availableTimeSlots(c, "2026-11-13", new Date(2026, 10, 13, 20, 10))).toEqual([]);
  });
  it("antecedência também filtra: 3 h às 10:10 deixa 13:30 em diante hoje", () => {
    const hoje = availableTimeSlots(cfg({ minLeadHours: 3 }), "2026-11-13", new Date(2026, 10, 13, 10, 10));
    expect(hoje[0]).toBe("13:30");
  });
  it("validateOrder: slot válido, fora da grade e horário que já passou hoje", () => {
    const now = new Date(2026, 10, 13, 10, 10);
    const base = state({ date: "2026-11-13", time: "15:30", quantities: { "trad-1": 1 } });
    expect(validateOrder(cfg(), base, now).time).toBeUndefined();
    expect(validateOrder(cfg(), { ...base, time: "15:20" }, now).time).toBe("Escolha um dos horários da lista.");
    expect(validateOrder(cfg(), { ...base, time: "09:00" }, now).time).toBe("Esse horário já passou. Escolha outro horário.");
    expect(validateOrder(cfg(), { ...base, time: "" }, now).time).toBe("Escolha o horário.");
  });
  it("a mensagem mostra o horário escolhido", () => {
    expect(buildOrderMessage(cfg(), state({ date: "2026-11-20", time: "15:30", quantities: { "trad-1": 1 } }))).toContain("Para o dia sex, 20/11 às 15:30");
  });
  it("schema: passo 5..120 divisor de 60 (ou múltiplo), start < end e HH:MM", () => {
    const bad = (extra: Record<string, unknown>) => validateSiteConfig({ ...caixaInput(), order: { ...caixaInput().order, ...extra } });
    expect(bad({ timeStepMinutes: 4 })).toMatchObject({ ok: false });
    expect(bad({ timeStepMinutes: 121 })).toMatchObject({ ok: false });
    expect(bad({ timeStepMinutes: 25 })).toMatchObject({ ok: false });
    expect(bad({ timeStepMinutes: 45 })).toMatchObject({ ok: false });
    expect(bad({ timeStepMinutes: 15 })).toMatchObject({ ok: true });
    expect(bad({ timeStepMinutes: 120 })).toMatchObject({ ok: true });
    expect(bad({ timeRange: { start: "20:00", end: "08:00" } })).toMatchObject({ ok: false });
    expect(bad({ timeRange: { start: "08:00", end: "08:00" } })).toMatchObject({ ok: false });
    expect(bad({ timeRange: { start: "8:00", end: "20:00" } })).toMatchObject({ ok: false });
    expect(cfg().order.timeStepMinutes).toBe(30);
    expect(cfg().order.timeRange).toEqual({ start: "08:00", end: "20:00" });
  });
});

describe("endereço de entrega (texto ou CEP)", () => {
  const entrega = () =>
    cfg({
      fulfillmentOptions: [
        { key: "retirada", label: "Retirada" },
        { key: "entrega", label: "Entrega", requiresAddress: true },
      ],
    });
  const base = (over: Partial<OrderState> = {}) =>
    state({ date: "2026-11-20", time: "15:00", fulfillment: "entrega", quantities: { "trad-1": 1 }, ...over });
  const now = new Date(2026, 10, 13, 10, 0);

  it("detecta e formata CEP com ou sem hífen/espaços/pontos", () => {
    expect(parseCep("89010000")).toBe("89010-000");
    expect(parseCep("89010-000")).toBe("89010-000");
    expect(parseCep(" 89 010 - 000 ")).toBe("89010-000");
    expect(parseCep("89.010-000")).toBe("89010-000");
    expect(parseCep("8901000")).toBeNull();
    expect(parseCep("890100000")).toBeNull();
    expect(parseCep("Rua 89010000")).toBeNull();
    expect(parseCep("")).toBeNull();
    expect(formatAddress("89010000")).toBe("CEP 89010-000");
    expect(formatAddress("  Rua das Flores,   123 \n Centro ")).toBe("Rua das Flores, 123, Centro");
  });
  it("mensagem: linhas Endereço/Complemento logo após Como receber, só na entrega", () => {
    const c = entrega();
    const out = buildOrderMessage(c, base({ address: "Rua das Flores, 123, Centro", addressNote: "Portão azul" }));
    const lines = out.split("\n");
    const i = lines.indexOf("Como receber: Entrega");
    expect(lines[i + 1]).toBe("Endereço: Rua das Flores, 123, Centro");
    expect(lines[i + 2]).toBe("Complemento: Portão azul");
    expect(buildOrderMessage(c, base({ address: "89010-000" }))).toContain("Endereço: CEP 89010-000");
    expect(buildOrderMessage(c, base({ address: "89010000" }))).not.toContain("Complemento:");
  });
  it("retirada: o endereço digitado não entra na mensagem (mas continua no estado)", () => {
    const c = entrega();
    const s = base({ fulfillment: "retirada", address: "Rua das Flores, 123", addressNote: "Portão azul" });
    const out = buildOrderMessage(c, s);
    expect(out).toContain("Como receber: Retirada");
    expect(out).not.toContain("Endereço");
    expect(out).not.toContain("Flores");
    expect(out).not.toContain("Portão");
    expect(s.address).toBe("Rua das Flores, 123");
  });
  it("sem opção que exija endereço, nada muda (retrocompatível)", () => {
    const c = cfg({ fulfillmentOptions: [{ key: "entrega", label: "Entrega" }] });
    const s = base({ address: "Rua X, 1" });
    expect(buildOrderMessage(c, s)).not.toContain("Endereço");
    expect(validateOrder(c, s, now).address).toBeUndefined();
  });
  it("validação pt-BR: obrigatório, curto, CEP válido, limites", () => {
    const c = entrega();
    expect(validateOrder(c, base(), now).address).toBe("Informe o endereço de entrega ou o CEP.");
    expect(validateOrder(c, base({ address: "   " }), now).address).toBe("Informe o endereço de entrega ou o CEP.");
    expect(validateOrder(c, base({ address: "Rua 1" }), now).address).toBe("Esse endereço está muito curto: informe rua e número ou o CEP.");
    expect(validateOrder(c, base({ address: "12345" }), now).address).toMatch(/muito curto/);
    expect(validateOrder(c, base({ address: "123456789" }), now).address).toMatch(/muito curto/); // sem letra
    expect(validateOrder(c, base({ address: "Rua A, 12" }), now).address).toBeUndefined();
    expect(validateOrder(c, base({ address: "Rua A 1" }), now).address).toMatch(/muito curto/); // 5 úteis
    expect(validateOrder(c, base({ address: "89010-000" }), now).address).toBeUndefined();
    expect(validateOrder(c, base({ address: "Rua das Flores, 123" }), now).address).toBeUndefined();
    expect(validateOrder(c, base({ address: "x".repeat(201) }), now).address).toMatch(/200/);
    expect(validateOrder(c, base({ address: "89010-000", addressNote: "y".repeat(121) }), now).addressNote).toMatch(/120/);
    expect(validateOrder(c, base({ address: "89010-000", addressNote: "y".repeat(120) }), now).addressNote).toBeUndefined();
    // CEP incompleto ("123", 7 dígitos) não é CEP e, sem letra/tamanho de endereço, é orientado em vez de aceito
    expect(parseCep("123")).toBeNull();
    expect(validateOrder(c, base({ address: "123" }), now).address).toBe("Esse endereço está muito curto: informe rua e número ou o CEP.");
    expect(validateOrder(c, base({ address: "8901000" }), now).address).toMatch(/muito curto/);
    // retirada não exige
    expect(validateOrder(c, base({ fulfillment: "retirada" }), now).address).toBeUndefined();
  });
  it("foco: o endereço vem depois da entrega e antes dos itens", () => {
    const errs = validateOrder(entrega(), state({ date: "2026-11-20", time: "15:00", fulfillment: "entrega" }), now);
    expect(firstErrorField(errs)).toBe("address");
  });
  it("acentos, quebras e caracteres especiais ficam codificados no link e voltam intactos", () => {
    const c = entrega();
    const msg = buildOrderMessage(c, base({ address: "Av. São João & Cia, nº 45 #2\nBairro: Ágüas Claras", addressNote: "Ao lado da padaria 100%" }));
    expect(msg).toContain("Endereço: Av. São João & Cia, nº 45 #2, Bairro: Ágüas Claras");
    const link = whatsappLink("5511922223333", msg);
    expect(link).not.toMatch(/[\s&#](?!.*text=)/);
    expect(decodeURIComponent(link.split("?text=")[1]!)).toBe(msg);
  });
  it("template configurável com {endereco} e {complemento}", () => {
    const c = cfg({
      fulfillmentOptions: [{ key: "entrega", label: "Entrega", requiresAddress: true }],
      messageTemplate: "{itens}\nLevar em: {endereco}\nRef.: {complemento}",
    });
    expect(buildOrderMessage(c, base({ address: "89010-000" }))).toBe("1 × Produto trad 1 Gama\nLevar em: CEP 89010-000");
    expect(validateSiteConfig({ ...caixaInput(), order: { ...caixaInput().order, messageTemplate: "{enderco}" } })).toMatchObject({ ok: false });
  });
  it("campo novo é opcional com default false", () => {
    expect(cfg({ fulfillmentOptions: [{ key: "a", label: "A" }] }).order.fulfillmentOptions[0]!.requiresAddress).toBe(false);
  });
});

describe("horário que deixa de estar disponível (relógio avança)", () => {
  const c = () => cfg();
  const s = state({ date: "2026-11-13", time: "14:00", quantities: { "trad-1": 1 } });
  it("com 'agora', horário passado sai da mensagem; sem 'agora', fica", () => {
    expect(buildOrderMessage(c(), s, new Date(2026, 10, 13, 13, 50))).toContain("Para o dia sex, 13/11 às 14:00");
    const later = buildOrderMessage(c(), s, new Date(2026, 10, 13, 14, 10));
    expect(later).not.toContain("14:00");
    expect(later).toContain("Para o dia sex, 13/11\n");
  });
  it("normalizeOrderState zera o horário indisponível e mantém o resto", () => {
    const n = normalizeOrderState(c(), s, new Date(2026, 10, 13, 14, 10));
    expect(n.time).toBe("");
    expect(n.quantities).toEqual(s.quantities);
    expect(normalizeOrderState(c(), s, new Date(2026, 10, 13, 13, 0))).toBe(s);
    expect(normalizeOrderState(c(), { ...s, date: "2026-11-14" }, new Date(2026, 10, 13, 23, 0)).time).toBe("14:00");
  });
  it("mensagem de data sem horários e de data passada", () => {
    const night = new Date(2026, 10, 13, 21, 0);
    expect(validateOrder(c(), { ...s, time: "" , date: "2026-11-13" }, night).date).toMatch(/Sem horários disponíveis nessa data\. Escolha a partir de sáb, 14\/11\./);
    expect(validateOrder(c(), { ...s, time: "", date: "2026-11-12" }, night).date).toMatch(/já passou/);
  });
});
