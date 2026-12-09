import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import path from "node:path";
import { afterEach, describe, expect, it, vi } from "vitest";
import { loadSiteConfig } from "@/site-config/load";
import { buildRobots, buildSitemap, pageUrl } from "@/site-config/seo";
import { parseSiteDomain, withSiteDomain } from "@/site-config/site-domain";
import { publishErrors, validateSiteConfig } from "@/site-config/validate";

const repo = path.resolve(__dirname, "..", "..", "..");
const productionFile = path.join(repo, "clients", "empadas", "site-config.production.json");
const exampleFile = path.join(repo, "clients", "empadas", "site-config.example.json");
const readJson = (f: string) => JSON.parse(readFileSync(f, "utf8"));
// Domínio de TESTE: não é o domínio da cliente (que ainda não existe).
const DOMAIN = "https://exemplo.com.br";

describe("parseSiteDomain", () => {
  it("aceita origem https sem barra final", () => {
    expect(parseSiteDomain(DOMAIN)).toEqual({ ok: true, value: DOMAIN });
    expect(parseSiteDomain("https://www.lena.exemplo.com.br")).toMatchObject({ ok: true });
  });
  it.each(["https://lena-empadas.pages.dev", "https://sapatos.com.br", "https://lena.exemplo.com.br", "https://sites.example.org"])(
    "aceita domínio com a letra s: %s",
    (v) => {
      expect(parseSiteDomain(v)).toEqual({ ok: true, value: v });
    },
  );
  it.each([undefined, "", "   "])("ausente (%j): mensagem em português pedindo SITE_DOMAIN", (v) => {
    const r = parseSiteDomain(v);
    expect(r.ok).toBe(false);
    if (!r.ok) expect(r.error).toMatch(/SITE_DOMAIN não definido/);
  });
  it.each([
    "http://exemplo.com.br",
    "exemplo.com.br",
    "https://exemplo.com.br/",
    "https://exemplo.com.br/loja",
    "https://exemplo.com.br:8443",
    "https://Exemplo.com.br",
    "https://exemplo.com.br?x=1",
    "https://usuario@exemplo.com.br",
    "https://localhost",
    "https://127.0.0.1",
    " https://exemplo.com.br",
    "https://exemplo.com.br ",
    "https://exemplo .com.br",
    "https://exemplo.com.br	x",
    "https://exemplo..com.br",
  ])("rejeita %j", (v) => {
    const r = parseSiteDomain(v);
    expect(r.ok).toBe(false);
    if (!r.ok) expect(r.error).toMatch(/SITE_DOMAIN inválido/);
  });
});

describe("config de produção da Lena", () => {
  it("está em sincronia com o example + overrides (catálogo com uma só fonte)", () => {
    expect(() => execFileSync("node", [path.join(repo, "scripts", "gen-site-config-production.mjs"), "--check"], { stdio: "pipe" })).not.toThrow();
  });

  it("produtos, categorias, variantes e preços são idênticos aos do example", () => {
    const prod = readJson(productionFile);
    const ex = readJson(exampleFile);
    for (const k of ["products", "categories", "boxSizes", "theme", "navigation"]) expect(prod[k]).toEqual(ex[k]);
  });

  it("não é demo, é publicável e só falta o domínio (canonicalUrl vem de SITE_DOMAIN)", () => {
    const parsed = validateSiteConfig(readJson(productionFile));
    expect(parsed.ok).toBe(true);
    if (!parsed.ok) return;
    expect(parsed.config.isDemo).toBe(false);
    expect(parsed.config.publishable).toBe(true);
    expect(parsed.config.seo.canonicalUrl).toBeNull();
    const { config, errors } = withSiteDomain(parsed.config, { SITE_DOMAIN: DOMAIN });
    expect(errors).toEqual([]);
    expect(publishErrors(config)).toEqual([]);
  });

  it("não inventa o que a cliente não informou", () => {
    const c = readJson(productionFile);
    expect(c.contact).toMatchObject({ publicAddress: null, deliveryInfo: null });
    // Dias de atendimento: vêm do texto que a cliente mandou (pronta entrega terça e quarta; pedidos maiores com 2 dias).
    expect(c.contact.hours).toBe("Pronta entrega às terças e quartas-feiras. Pedidos maiores, com 2 dias de antecedência.");
    expect(c.sections.orderInfo.heading).toBe("Informações sobre os pedidos");
    expect(c.sections.orderInfo.paragraphs).toHaveLength(2);
    // Instagram informado pelo proprietário em 07/12/2026.
    expect(c.contact.instagramUrl).toBe("https://www.instagram.com/lenaempadass/");
    const find = (key: string) => c.products.find((p: { key: string }) => p.key === key);
    const salgados = c.products.filter((p: { categoryKeys: string[]; status: string }) => p.categoryKeys.includes("salgados") && p.status === "PUBLISHED");
    expect(salgados.length).toBeGreaterThan(0);
    for (const p of salgados) expect(p.description).toBeNull();
    expect(c.products.filter((p: { status: string }) => p.status === "ARCHIVED").length).toBeGreaterThan(0);
    expect(find("quiche-lorraine")).toBeDefined();
    expect(JSON.stringify(c)).not.toMatch(/\bexemplo\b|demonstra/i);
  });

  it("canonical, sitemap e robots usam o domínio informado", () => {
    const parsed = validateSiteConfig(readJson(productionFile));
    if (!parsed.ok) throw new Error("config inválida");
    const { config } = withSiteDomain(parsed.config, { SITE_DOMAIN: DOMAIN });
    expect(pageUrl(config, "home", true)).toBe(`${DOMAIN}/`);
    expect(pageUrl(config, "cardapio", true)).toBe(`${DOMAIN}/cardapio/`);
    expect(buildSitemap(config).every((s) => s.url.startsWith(DOMAIN + "/"))).toBe(true);
    expect(buildRobots(config)).toMatchObject({ rules: { allow: "/" }, sitemap: `${DOMAIN}/sitemap.xml` });
  });
});

describe("loadSiteConfig em produção com SITE_DOMAIN", () => {
  afterEach(() => vi.unstubAllEnvs());

  it("sem SITE_DOMAIN o build falha com mensagem clara em português", () => {
    vi.stubEnv("CATALOG_ENV", "production");
    vi.stubEnv("SITE_CONFIG_PATH", productionFile);
    vi.stubEnv("SITE_DOMAIN", "");
    expect(() => loadSiteConfig()).toThrow(/SITE_DOMAIN não definido/);
  });

  it("com formato inválido (barra final) falha", () => {
    vi.stubEnv("CATALOG_ENV", "production");
    vi.stubEnv("SITE_CONFIG_PATH", productionFile);
    vi.stubEnv("SITE_DOMAIN", "https://exemplo.com.br/");
    expect(() => loadSiteConfig()).toThrow(/SITE_DOMAIN inválido/);
  });

  it("com SITE_DOMAIN válido injeta o canonical e fica indexável", () => {
    vi.stubEnv("CATALOG_ENV", "production");
    vi.stubEnv("SITE_CONFIG_PATH", productionFile);
    vi.stubEnv("SITE_DOMAIN", DOMAIN);
    const c = loadSiteConfig();
    expect(c.seo.canonicalUrl).toBe(DOMAIN);
    expect(c.isDemo).toBe(false);
  });

  it("o demo continua barrado em produção, mesmo com SITE_DOMAIN", () => {
    vi.stubEnv("CATALOG_ENV", "production");
    vi.stubEnv("SITE_CONFIG_PATH", exampleFile);
    vi.stubEnv("SITE_DOMAIN", DOMAIN);
    expect(() => loadSiteConfig()).toThrow(/isDemo=true/);
  });

  it("em preview SITE_DOMAIN é ignorado", () => {
    vi.stubEnv("CATALOG_ENV", "preview");
    vi.stubEnv("SITE_CONFIG_PATH", exampleFile);
    vi.stubEnv("SITE_DOMAIN", DOMAIN);
    expect(loadSiteConfig().seo.canonicalUrl).toBeNull();
  });
});
