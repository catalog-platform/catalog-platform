import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import { publishErrors, validateSiteConfig } from "@/site-config/validate";
import { formatPrice, menuSections, whatsappLink } from "@/site-config/format";
import { tenantA } from "./fixtures";

const example = () =>
  JSON.parse(readFileSync(path.resolve(__dirname, "../../../clients/empadas/site-config.example.json"), "utf8"));

describe("validateSiteConfig", () => {
  it("aceita o exemplo de demonstração das empadas", () => {
    expect(validateSiteConfig(example()).ok).toBe(true);
  });

  it("aceita fixture válida", () => {
    expect(validateSiteConfig(tenantA()).ok).toBe(true);
  });

  it("rejeita cor inválida", () => {
    const c = tenantA();
    c.theme.colors.primary = "red";
    expect(validateSiteConfig(c).ok).toBe(false);
  });

  it.each(["javascript:alert(1)", "http://inseguro.example", "//evil.example", "data:text/html,x"])(
    "rejeita link perigoso %s",
    (href) => {
      const c = tenantA();
      c.navigation = [{ label: "x", href }];
      expect(validateSiteConfig(c).ok).toBe(false);
    },
  );

  it("rejeita chaves de categoria e produto duplicadas", () => {
    const c = tenantA();
    c.categories.push({ ...c.categories[0]! });
    c.products.push({ ...c.products[0]! });
    const r = validateSiteConfig(c);
    expect(r.ok).toBe(false);
    if (!r.ok) {
      expect(r.errors.join("\n")).toContain("categories: chave duplicada");
      expect(r.errors.join("\n")).toContain("products: chave duplicada");
      expect(r.errors.join("\n")).toContain("products: slug duplicado");
    }
  });

  it("rejeita produto apontando para categoria inexistente", () => {
    const c = tenantA();
    c.products[0]!.categoryKeys = ["nao-existe"];
    const r = validateSiteConfig(c);
    expect(r.ok).toBe(false);
  });
});

describe("publishErrors", () => {
  it("bloqueia o exemplo de demonstração", () => {
    const r = validateSiteConfig(example());
    if (!r.ok) throw new Error("exemplo deveria ser válido");
    const errors = publishErrors(r.config).join("\n");
    expect(errors).toContain("isDemo=true");
    expect(errors).toContain("publishable=false");
    expect(errors).toContain("placeholders");
  });

  it("aceita fixture completa", () => {
    expect(publishErrors(tenantA())).toEqual([]);
  });

  it("exige preço para produto publicado; foto é opcional (o catálogo funciona com a ilustração de reserva)", () => {
    const c = tenantA();
    c.products[0]!.priceCents = null;
    c.products[0]!.imageUrl = null;
    const errors = publishErrors(c).join("\n");
    expect(errors).toContain("priceCents obrigatório");
    expect(errors).not.toContain("foto");
  });

  it("exige WhatsApp real", () => {
    const c = tenantA();
    c.contact.whatsappE164 = null;
    expect(publishErrors(c).join("\n")).toContain("whatsappE164");
  });
});

describe("format", () => {
  it("formata preço em reais", () => {
    expect(formatPrice(1250).replace(/\s/g, " ")).toBe("R$ 12,50");
  });

  it("monta link de WhatsApp com mensagem codificada", () => {
    expect(whatsappLink("5511911111111", "Olá! Quero 2.")).toBe(
      "https://wa.me/5511911111111?text=Ol%C3%A1!%20Quero%202.",
    );
  });

  it("lista só categorias ativas com produtos publicados, ordenadas", () => {
    const sections = menuSections(tenantA());
    expect(sections.map((s) => s.category.key)).toEqual(["salgados"]);
    expect(sections[0]!.products.map((p) => p.key)).toEqual(["item-1"]);
  });
});
