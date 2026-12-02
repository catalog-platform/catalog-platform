import { readFileSync } from "node:fs";
import path from "node:path";
import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { Storefront } from "@/components/Storefront";
import { activeSeasonal } from "@/site-config/format";
import { pageMetadata } from "@/site-config/seo";
import { siteConfigSchema, type SiteConfig, type SiteConfigInput } from "@/site-config/schema";
import { publishErrors, validateSiteConfig } from "@/site-config/validate";
import { caixaInput, legacyTenantA, tenantC } from "./fixtures";

const example = () =>
  JSON.parse(readFileSync(path.resolve(__dirname, "../../../clients/empadas/site-config.example.json"), "utf8"));

/** Fixture fictícia com o destaque ligado (texto de teste, não da Lena). */
function withSeasonal(extra: Record<string, unknown> = {}): SiteConfig {
  const input = caixaInput() as SiteConfigInput & { sections?: Record<string, unknown> };
  input.sections = {
    ...(input.sections ?? {}),
    seasonal: { label: "Edição de teste", subtitle: "Subtítulo de teste.", navBadge: "teste", ...extra },
  };
  return siteConfigSchema.parse(input);
}
const render = (c: SiteConfig, page: "home" | "menu" | "order" | "contact") => renderToStaticMarkup(<Storefront config={c} page={page} />);
const nav = (c: SiteConfig) => ({ ...c, navigation: [{ label: "Início", href: "/" }, { label: "Cardápio", href: "/cardapio" }] });

describe("destaque sazonal (sections.seasonal)", () => {
  it("campo opcional: configs antigas e a fixture sem o campo ficam com null e sem marcação", () => {
    const old = siteConfigSchema.parse(legacyTenantA());
    expect(old.sections.seasonal).toBeNull();
    expect(activeSeasonal(old)).toBeNull();
    const c = tenantC();
    expect(c.sections.seasonal).toBeNull();
    for (const page of ["home", "menu", "order", "contact"] as const) {
      const html = render(nav(c), page);
      expect(html, page).not.toContain("data-seasonal");
      expect(html, page).not.toContain("sazonal");
      expect(html, page).not.toContain("nav-selo");
    }
  });

  it("defaults: enabled true, CTA 'Ver o cardápio' para /cardapio, sem etiqueta no menu", () => {
    const s = withSeasonal().sections.seasonal!;
    expect(s.enabled).toBe(true);
    expect(s.ctaLabel).toBe("Ver o cardápio");
    expect(s.ctaHref).toBe("/cardapio");
    expect(s.navBadge).toBe("teste");
    expect(s.builderNote).toBeNull();
    const bare = siteConfigSchema.parse({ ...caixaInput(), sections: { seasonal: { label: "Só o rótulo" } } });
    expect(bare.sections.seasonal).toMatchObject({ subtitle: null, navBadge: null, builderNote: null, ctaHref: "/cardapio" });
  });

  it("ligado: home mostra rótulo, subtítulo e CTA; cardápio e encomendar mostram o carimbo; contato não", () => {
    const c = nav(withSeasonal({ builderNote: "Nota do pedido." }));
    const home = render(c, "home");
    expect(home).toContain("Edição de teste");
    expect(home).toContain("Subtítulo de teste.");
    expect(home).toMatch(/href="\/cardapio"[^>]*>Ver o cardápio/);
    expect(home.match(/<h1/g)).toHaveLength(1); // o destaque não cria outro título principal
    expect(render(c, "menu")).toContain("Edição de teste");
    const order = render(c, "order");
    expect(order).toContain("Edição de teste");
    expect(order).toContain("Nota do pedido.");
    expect(render(c, "contact")).not.toContain("data-seasonal");
  });

  it("etiqueta do menu é decorativa: o nome acessível do link continua 'Cardápio'", () => {
    expect(render(nav(withSeasonal()), "home")).toContain('aria-hidden="true"> teste');
  });

  it("etiqueta do menu só no item cujo href é o do CTA", () => {
    const html = render(nav(withSeasonal()), "home");
    expect(html.match(/nav-selo/g)).toHaveLength(1);
    expect(html).toMatch(/Cardápio<span class="nav-selo" aria-hidden="true"> teste<\/span>/);
    expect(render(nav(withSeasonal({ navBadge: null })), "home")).not.toContain("nav-selo");
  });

  it("cardápio não repete o rótulo quando o título da página já o diz", () => {
    const c = withSeasonal({ label: "Cardápio de teste" });
    c.sections.menu.heading = "Cardápio de\nteste";
    expect(render(c, "menu")).not.toContain("data-seasonal");
    c.sections.menu.heading = "Cardápio";
    expect(render(c, "menu")).toContain("data-seasonal");
  });

  it("enabled:false desliga tudo sem apagar os textos", () => {
    const c = nav(withSeasonal({ enabled: false }));
    expect(c.sections.seasonal?.label).toBe("Edição de teste");
    expect(activeSeasonal(c)).toBeNull();
    for (const page of ["home", "menu", "order"] as const) {
      const html = render(c, page);
      expect(html, page).not.toContain("data-seasonal");
      expect(html, page).not.toContain("nav-selo");
    }
  });

  it("validação: rótulo obrigatório e curto; link só interno", () => {
    const bad = (seasonal: unknown) =>
      validateSiteConfig({ ...caixaInput(), sections: { seasonal } }).ok;
    expect(bad({ label: "Ok" })).toBe(true);
    expect(bad({})).toBe(false);
    expect(bad({ label: "" })).toBe(false);
    expect(bad({ label: "x".repeat(41) })).toBe(false);
    expect(bad({ label: "Ok", ctaHref: "https://exemplo.com" })).toBe(false);
    expect(bad({ label: "Ok", ctaHref: "//exemplo.com" })).toBe(false);
    expect(bad({ label: "Ok", ctaHref: "javascript:alert(1)" })).toBe(false);
    expect(bad({ label: "Ok", ctaHref: "/encomendar" })).toBe(true);
    expect(bad({ label: "Ok", navBadge: "x".repeat(25) })).toBe(false);
    expect(bad(null)).toBe(true);
  });

  it("placeholder [...] no destaque bloqueia produção", () => {
    const c = withSeasonal({ label: "[Rótulo]" });
    expect(publishErrors(c).join(" ")).toContain("placeholders");
  });

  it("o exemplo da Lena liga o destaque 'Cardápio de fim de ano', sem datas nem 'Natal', e segue demo", () => {
    const r = validateSiteConfig(example());
    if (!r.ok) throw new Error(r.errors.join("; "));
    const cfg = r.config;
    expect(cfg.isDemo).toBe(true);
    expect(cfg.publishable).toBe(false);
    expect(cfg.sections.seasonal).toMatchObject({ enabled: true, label: "Cardápio de fim de ano", ctaLabel: "Ver o cardápio", ctaHref: "/cardapio" });
    const home = render(cfg, "home");
    expect(home).toContain("Cardápio de fim de ano");
    expect(render(cfg, "menu")).toContain("Cardápio de<br/>fim de ano");
    expect(render(cfg, "order")).toContain("cardápio de fim de ano");
    const all = JSON.stringify(cfg.sections.seasonal) + cfg.seo.title + cfg.seo.description + JSON.stringify(cfg.seo.pages) + cfg.sections.menu.intro + cfg.sections.builder.intro;
    expect(all).not.toMatch(/natal|\d{1,2}\/\d{1,2}|dezembro|até o dia|válid/i);
  });

  it("SEO da Lena menciona o cardápio de fim de ano na home e no cardápio", () => {
    const cfg = siteConfigSchema.parse(example());
    const home = pageMetadata(cfg, "home");
    const menu = pageMetadata(cfg, "cardapio");
    expect(String(home.title)).toContain("Cardápio de fim de ano");
    expect(String(home.description)).toContain("cardápio de fim de ano");
    expect(String(menu.title)).toContain("Cardápio de fim de ano");
    expect(String(menu.description)).toContain("cardápio de fim de ano");
  });
});
