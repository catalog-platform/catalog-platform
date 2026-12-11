import { mkdtempSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { afterEach, describe, expect, it, vi } from "vitest";
import { resolveCatalogEnv } from "@/site-config/env";
import { loadSiteConfig } from "@/site-config/load";
import { isIndexable, publishErrors } from "@/site-config/validate";
import { tenantA } from "./fixtures";

describe("resolveCatalogEnv (falha fechado)", () => {
  it("aceita production e preview explícitos", () => {
    expect(resolveCatalogEnv({ CATALOG_ENV: "production", NODE_ENV: "production" })).toBe("production");
    expect(resolveCatalogEnv({ CATALOG_ENV: "preview", NODE_ENV: "production" })).toBe("preview");
  });

  it("assume preview apenas fora de NODE_ENV=production", () => {
    expect(resolveCatalogEnv({ NODE_ENV: "development" })).toBe("preview");
    expect(resolveCatalogEnv({})).toBe("preview");
  });

  it.each([undefined, "prod", "Production", ""])("lança erro em build de produção com CATALOG_ENV=%s", (v) => {
    expect(() => resolveCatalogEnv({ CATALOG_ENV: v, NODE_ENV: "production" })).toThrow(/CATALOG_ENV inválido/);
  });
});

describe("loadSiteConfig", () => {
  afterEach(() => vi.unstubAllEnvs());

  const writeConfig = (config: unknown) => {
    const file = path.join(mkdtempSync(path.join(tmpdir(), "sc-")), "site.json");
    writeFileSync(file, JSON.stringify(config));
    return file;
  };

  it("em production bloqueia demo", () => {
    const c = tenantA();
    c.isDemo = true;
    vi.stubEnv("SITE_CONFIG_PATH", writeConfig(c));
    vi.stubEnv("CATALOG_ENV", "production");
    expect(() => loadSiteConfig()).toThrow(/não publicável/);
  });

  it("em production aceita config completa", () => {
    vi.stubEnv("SITE_CONFIG_PATH", writeConfig(tenantA()));
    vi.stubEnv("CATALOG_ENV", "production");
    vi.stubEnv("SITE_DOMAIN", "https://exemplo.com.br");
    expect(loadSiteConfig().tenantKey).toBe("tenant-a");
  });

  it("em preview aceita demo", () => {
    const c = tenantA();
    c.isDemo = true;
    vi.stubEnv("SITE_CONFIG_PATH", writeConfig(c));
    vi.stubEnv("CATALOG_ENV", "preview");
    expect(loadSiteConfig().isDemo).toBe(true);
  });
});

describe("regras de publicação adicionais", () => {
  it("só indexa se não for demo e for publicável", () => {
    expect(isIndexable(tenantA())).toBe(true);
    expect(isIndexable({ ...tenantA(), isDemo: true })).toBe(false);
    expect(isIndexable({ ...tenantA(), publishable: false })).toBe(false);
  });

  it.each(["//evil.example/x.jpg", "/\\evil.example/x.jpg", "https://evil.example/x.jpg"])(
    "rejeita imagem que não é arquivo interno: %s",
    (url) => {
      const c = tenantA();
      c.products[0]!.imageUrl = url;
      expect(publishErrors(c).join("\n")).toContain("hosts remotos");
    },
  );

  it("rejeita imagem remota e produto sem categoria ativa", () => {
    const c = tenantA();
    c.products[0]!.imageUrl = "https://cdn.outro.example/foto.jpg";
    c.categories.forEach((cat) => (cat.active = false));
    const errors = publishErrors(c).join("\n");
    expect(errors).toContain("hosts remotos");
    expect(errors).toContain("categoria ativa");
  });
});
