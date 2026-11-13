import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { EmptyState, ErrorState, Skeleton } from "@/components/feedback";
import { Price, ProductCard } from "@/components/ProductCard";
import { NavMenu } from "@/components/NavMenu";
import { themeVars } from "@/site-config/theme";
import { tenantA, tenantB } from "./fixtures";

describe("feedback", () => {
  it("ErrorState usa role=alert e mostra a ação", () => {
    const out = renderToStaticMarkup(
      <ErrorState title="Falhou" action={<button>Tentar novamente</button>}>
        Detalhe
      </ErrorState>,
    );
    expect(out).toContain('role="alert"');
    expect(out).toContain("Tentar novamente");
  });

  it("EmptyState não usa role=alert", () => {
    expect(renderToStaticMarkup(<EmptyState title="Vazio">Próximo passo</EmptyState>)).not.toContain("alert");
  });

  it("Skeleton é oculto para leitores de tela", () => {
    expect(renderToStaticMarkup(<Skeleton lines={2} />)).toContain('aria-hidden="true"');
  });
});

describe("ProductCard", () => {
  const product = tenantA().products[0]!;

  it("mostra preço, unidade e link Pedir para o montador", () => {
    const out = renderToStaticMarkup(<ProductCard product={product} whatsappE164="5511911111111" />);
    expect(out).toContain("Item Alfa Um");
    expect(out).toContain("/ unidade");
    expect(out).toContain('href="/encomendar?sabor=item-1"');
    expect(out).not.toContain("wa.me");
  });

  it("omite preço nulo e WhatsApp ausente sem quebrar", () => {
    const out = renderToStaticMarkup(<ProductCard product={{ ...product, priceCents: null }} whatsappE164={null} />);
    expect(out).not.toContain("R$");
    expect(out).not.toContain("wa.me");
  });

  it("Price formata em reais", () => {
    expect(renderToStaticMarkup(<Price cents={990} unit="kit" />).replace(/&nbsp;|\s/g, " ")).toContain("R$ 9,90");
  });
});

describe("NavMenu", () => {
  it("renderiza fechado, com aria-expanded e aria-controls", () => {
    const out = renderToStaticMarkup(<NavMenu items={tenantA().navigation} />);
    expect(out).toContain('aria-expanded="false"');
    expect(out).toContain('aria-controls="nav-list"');
    expect(out).toContain('data-open="false"');
  });
});

describe("themeVars", () => {
  it("expõe os tokens do tenant", () => {
    expect((themeVars(tenantB()) as Record<string, string>)["--c-primary"]).toBe("#aa0000");
  });
});
