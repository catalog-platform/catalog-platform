import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { Storefront } from "@/components/Storefront";
import { tenantA, tenantB } from "./fixtures";

const PAGES = ["home", "menu", "order", "contact"] as const;
/** Todas as páginas do site concatenadas: os testes de conteúdo não dependem de qual rota o mostra. */
const html = (c: Parameters<typeof Storefront>[0]["config"]) =>
  PAGES.map((page) => renderToStaticMarkup(<Storefront config={c} page={page} />)).join("\n");

describe("Storefront", () => {
  it("renderiza marca, produtos e CTA do tenant A", () => {
    const out = html(tenantA());
    expect(out).toContain("Loja Alfa Teste");
    expect(out).toContain("Item Alfa Um");
    expect(out).toContain("Slogan alfa de teste");
    expect(out).toContain("https://wa.me/5511911111111");
    expect(out).not.toContain("Rascunho Alfa");
    expect(out).not.toContain("Categoria Inativa");
    expect(out).not.toContain("Demonstração:");
  });

  it("não mistura dados entre tenants (sem marca fixa no componente)", () => {
    const a = html(tenantA());
    const b = html(tenantB());
    expect(b).toContain("Casa Beta Teste");
    expect(b).toContain("Item Beta Um");
    expect(b).not.toContain("Alfa");
    expect(a).not.toContain("Beta");
    expect(b).toContain("--c-primary:#aa0000");
  });

  it("mostra estado claro quando não há WhatsApp configurado", () => {
    const out = html(tenantB());
    expect(out).toContain("O canal de contato ainda não foi configurado.");
    expect(out).not.toContain("wa.me");
  });

  it("mostra lista vazia com orientação quando nada está publicado", () => {
    const c = tenantA();
    c.products.forEach((p) => (p.status = "DRAFT"));
    const out = html(c);
    expect(out).toContain("O cardápio ainda está sendo preparado.");
  });

  it("rotula demonstração", () => {
    const c = tenantA();
    c.isDemo = true;
    expect(html(c)).toContain("Demonstração:");
  });
});
