import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { OrderBuilder } from "@/components/OrderBuilder";
import {
  BIG_ORDER_UNITS,
  DEFAULT_MESSAGE_TEMPLATE,
  MAX_NOTES,
  buildOrderMessage,
  emptyOrderState,
  isEmptyOrder,
  parseOrderState,
  serializeOrderState,
  validateOrder,
} from "@/site-config/order";
import { tenantC } from "./fixtures";

const config = tenantC();
const NOW = new Date(2026, 10, 13, 10, 0);

describe("persistência do pedido (sessionStorage)", () => {
  it("ida e volta: só quantidades > 0 e campos preenchidos", () => {
    const s = { ...emptyOrderState(), date: "2026-11-20", time: "15:00", name: "Ana", quantities: { "trad-1": 3, "esp-1": 0 } };
    const back = parseOrderState(config, serializeOrderState(s));
    expect(back).toMatchObject({ date: "2026-11-20", time: "15:00", name: "Ana", quantities: { "trad-1": 3 } });
    expect(JSON.parse(serializeOrderState(s)).quantities).toEqual({ "trad-1": 3 });
  });

  it("estado vazio, lixo, versão errada e JSON inválido viram nulo", () => {
    expect(isEmptyOrder(emptyOrderState())).toBe(true);
    expect(parseOrderState(config, null)).toBeNull();
    expect(parseOrderState(config, "")).toBeNull();
    expect(parseOrderState(config, "{não é json")).toBeNull();
    expect(parseOrderState(config, JSON.stringify({ v: 3, name: "x" }))).toBeNull(); // versão futura
    expect(parseOrderState(config, JSON.stringify({ v: 1, name: "x", quantities: { "trad-1": 2 } }))).toBeNull(); // formato antigo: descartado
    expect(parseOrderState(config, JSON.stringify({ v: 2 }))).toBeNull();
    expect(parseOrderState(config, "[1,2]")).toBeNull();
  });

  it("descarta produto que não existe mais, tipos errados, quantidade absurda e data que já passou", () => {
    const raw = JSON.stringify({
      v: 2,
      date: "2026-11-01",
      time: "15:00",
      fulfillment: "nao-existe",
      name: 42,
      notes: "x".repeat(500),
      quantities: { "trad-1": 5000, fantasma: 3, "esp-1": "2" },
    });
    const s = parseOrderState(config, raw, "2026-11-13")!;
    expect(s.quantities).toEqual({ "trad-1": 999 });
    expect(s.date).toBe("");
    expect(s.time).toBe("");
    expect(s.fulfillment).toBe("");
    expect(s.name).toBe("");
    expect(s.notes).toHaveLength(MAX_NOTES);
  });

  it("mantém a data de hoje em diante", () => {
    const raw = JSON.stringify({ v: 2, date: "2026-11-13", quantities: { "trad-1": 1 } });
    expect(parseOrderState(config, raw, "2026-11-13")!.date).toBe("2026-11-13");
  });

  it("o HTML do servidor é o montador vazio (nada restaurado na hidratação)", () => {
    const html = renderToStaticMarkup(<OrderBuilder config={config} />);
    expect(html).toContain('data-ready="false"');
    expect(html).not.toContain("restaurado");
    expect(html).toContain("<noscript>");
    expect(html).toContain("O montador precisa de JavaScript.");
    expect(html).toContain("Nada é enviado a servidor. O pedido fica só neste aparelho, nesta aba");
  });
});

describe("modelo padrão e erros", () => {
  it("linha de entrega: 'Como receber: ...' (e não a redundante 'Retirada/entrega: Retirada')", () => {
    expect(DEFAULT_MESSAGE_TEMPLATE).toContain("Como receber: {entrega}");
    expect(DEFAULT_MESSAGE_TEMPLATE).not.toContain("Retirada/entrega");
    const opt = config.order.fulfillmentOptions[0];
    if (!opt) return;
    const c = { ...config, order: { ...config.order, messageTemplate: null } };
    const msg = buildOrderMessage(c, { ...emptyOrderState(), fulfillment: opt.key, quantities: { "trad-1": 1 } });
    expect(msg).toContain(`Como receber: ${opt.messageLabel ?? opt.label}`);
  });

  it("template configurável segue valendo", () => {
    const c = { ...config, order: { ...config.order, messageTemplate: "Entrega: {entrega}" } };
    const opt = c.order.fulfillmentOptions[0];
    if (!opt) return;
    expect(buildOrderMessage(c, { ...emptyOrderState(), fulfillment: opt.key })).toBe(`Entrega: ${opt.messageLabel ?? opt.label}`);
  });

  it("sem horário na data: pede só a orientação da data, não 'Escolha o horário.'", () => {
    const c = { ...config, order: { ...config.order, minLeadHours: 0, timeSlots: ["09:00"] } };
    const noon = new Date(2026, 10, 13, 12, 0); // hoje já passou das 9h: sem horário hoje
    const e = validateOrder(c, { ...emptyOrderState(), date: "2026-11-13", quantities: { "trad-1": 1 } }, noon);
    expect(e.date).toMatch(/Sem horários disponíveis|já passou/);
    expect(e.time).toBeUndefined();
    const ok = validateOrder(c, { ...emptyOrderState(), date: "2026-11-14", quantities: { "trad-1": 1 } }, noon);
    expect(ok.time).toBe("Escolha o horário.");
  });

  it("limite de pedido grande é 500 unidades (só aviso)", () => {
    expect(BIG_ORDER_UNITS).toBe(500);
    expect(NOW.getFullYear()).toBe(2026);
  });
});
