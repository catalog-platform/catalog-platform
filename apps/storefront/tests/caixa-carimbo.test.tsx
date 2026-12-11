import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { BrandLink } from "@/components/BrandLink";
import { Storefront } from "@/components/Storefront";
import { ProductCardCaixa } from "@/components/caixa-carimbo/ProductCardCaixa";
import { Tray } from "@/components/caixa-carimbo/illustration";
import { WhatsAppButton } from "@/components/caixa-carimbo/WhatsAppButton";
import { instagramHandle } from "@/site-config/format";
import { contrastRatio, pickTextColor, themeVars } from "@/site-config/theme";
import { tenantA, tenantC } from "./fixtures";

const PAGES = ["home", "menu", "order", "contact"] as const;
/** Todas as páginas do site concatenadas: os testes de conteúdo não dependem de qual rota o mostra. */
const html = (c: Parameters<typeof Storefront>[0]["config"]) =>
  PAGES.map((page) => renderToStaticMarkup(<Storefront config={c} page={page} />)).join("\n");

describe("Storefront família caixa-carimbo", () => {
  const out = () => html(tenantC());

  it("renderiza hero, bandeja, carimbo e fita a partir da config", () => {
    const o = out();
    expect(o).toContain("Título gama um.");
    expect(o).toContain("Título gama dois.");
    expect(o).toContain("Montar caixa gama");
    expect(o).toContain("Fita gama");
    expect(o).toContain("ARCO GAMA");
    expect(o).toContain('aria-label="Bandeja gama de teste"');
    expect(o).toContain("vazio gama");
    expect(o).toContain("Kicker gama");
    expect(o).not.toContain(">exemplo<");
  });

  it("aplica os layouts de categoria com 'Pedir' por item e um CTA por categoria", () => {
    const o = out();
    expect(o).toContain("cat-talao");
    expect(o).toContain("cat-etiquetas");
    expect(o).toContain("cat-bandeja");
    expect(o).toContain("talao curto");
    expect(o).toContain("Produto trad 1 Gama");
    expect(o).toContain('href="/encomendar?sabor=esp-1"');
    expect(o).toContain('aria-label="Pedir Produto esp 1 Gama"');
    expect(o).not.toContain("Perguntar pelo WhatsApp");
    expect((o.match(/Encomendar estes sabores<\/a>/g) ?? []).length).toBe(4); // uma por categoria
    expect(o).toContain("https://wa.me/5511922223333?text="); // o WhatsApp direto continua no contato
    expect(o).not.toContain("Rascunho Gama");
  });

  it("mostra tamanhos de caixa em pontos, comanda, mensagem e remetente", () => {
    const o = out();
    expect(o).toContain("meia gama: 6 pontos");
    expect(o).toContain("cento gama: 100 pontos");
    expect(o).toContain("Passo gama 1");
    expect(o).toContain('data-label="Comanda gama ____"');
    expect(o).toContain("Olá gama!");
    expect(o).toContain("(11) 92222-3333");
    expect(o).toContain("Retirada na loja (fictício)");
    expect(o).toContain("Remetente gama");
    expect(o).toContain("<br/>");
  });

  it("sem WhatsApp, o botão fica desabilitado com rótulo, sem href e sem prometer reserva", () => {
    const c = tenantC();
    c.contact.whatsappE164 = null;
    const o = html(c);
    expect(o).toContain('aria-disabled="true"');
    expect(o).toContain("ativa quando o número for aprovado");
    expect(o).not.toContain("wa.me");
    expect(o).toContain("não reserva produtos");
  });

  it("em demonstração mostra banner, selo de exemplo e rótulos pendentes", () => {
    const c = tenantC();
    c.isDemo = true;
    c.contact.whatsappE164 = null;
    c.contact.hours = null;
    const o = html(c);
    expect(o).toContain("Demonstração:");
    expect(o).toContain(">exemplo<");
    expect(o).toContain("Pendente de aprovação");
  });

  it("fora de demonstração omite linhas de contato sem dado", () => {
    const c = tenantC();
    c.contact.hours = null;
    expect(html(c)).not.toContain("Horário de atendimento");
  });

  it("mostra o Instagram no contato (@perfil, link externo seguro) e omite sem URL", () => {
    const c = tenantC();
    c.contact.instagramUrl = "https://www.instagram.com/lenaempadass/";
    const o = html(c);
    expect(o).toContain('href="https://www.instagram.com/lenaempadass/"');
    expect(o).toContain("@lenaempadass");
    expect(o).toContain('rel="noopener noreferrer"');
    expect(o).toContain("(abre em nova aba)"); // aviso para leitor de tela
    expect(o).toContain('class="ig-tile"'); // selo com o ícone do Instagram
    expect(o).toMatch(/<svg class="ig-icone"[^>]*aria-hidden="true"/); // ícone decorativo: o nome acessível é o texto
    c.contact.instagramUrl = null;
    expect(html(c)).not.toContain("instagram.com");
  });

  it("mostra o nome de quem atende e os outros WhatsApps no contato, só o principal recebe a mensagem", () => {
    const c = tenantC();
    c.contact.whatsappE164 = "5511987654321";
    c.contact.whatsappName = "Ana";
    c.contact.otherContacts = [{ name: "Beto", whatsappE164: "5511912345678" }];
    const o = html(c);
    expect((o.match(/<dt[^>]*>WhatsApp<\/dt>/g) ?? []).length).toBe(1); // os dois números na mesma seção
    expect(o).toMatch(/class="wa-nome">Ana<[\s\S]*\(11\) 98765-4321[\s\S]*class="wa-nome">Beto<[\s\S]*\(11\) 91234-5678/);
    expect(o).toContain('href="https://wa.me/5511912345678"');
    expect(o).toContain("wa.me/5511987654321?text="); // botão da mensagem: número principal
    expect(o).not.toContain("wa.me/5511912345678?text=");
    c.contact.otherContacts = [];
    c.contact.whatsappName = null;
    expect(html(c)).not.toContain("wa-lista");
  });

  it("o tenant genérico também mostra o Instagram na página de contato", () => {
    const c = tenantA();
    c.contact.instagramUrl = "https://www.instagram.com/perfil.exemplo/";
    const o = renderToStaticMarkup(<Storefront config={c} page="contact" />);
    expect(o).toContain("@perfil.exemplo");
    expect(o).toContain('href="https://www.instagram.com/perfil.exemplo/"');
  });

  it("instagramHandle: perfil do Instagram vira @perfil; outra URL vira rótulo genérico", () => {
    expect(instagramHandle("https://www.instagram.com/lenaempadass/")).toBe("@lenaempadass");
    expect(instagramHandle("https://instagram.com/a.b_c")).toBe("@a.b_c");
    expect(instagramHandle("https://exemplo.com/lena")).toBe("Instagram");
    expect(instagramHandle("não é url")).toBe("Instagram");
  });

  it("home mostra 'Informações sobre os pedidos' (texto do cliente) e some sem o campo", () => {
    const c = tenantC();
    c.sections.orderInfo = {
      heading: "Informações gama",
      paragraphs: ["Parágrafo gama um.", "Parágrafo gama dois."],
      closing: "Fecho gama 🤎",
    };
    const home = renderToStaticMarkup(<Storefront config={c} page="home" />);
    expect(home).toContain('id="order-info-title"');
    expect(home).toContain("Informações gama");
    expect(home).toContain("Parágrafo gama um.");
    expect(home).toContain("Parágrafo gama dois.");
    expect(home).toContain("Fecho gama 🤎");
    // só na home
    expect(renderToStaticMarkup(<Storefront config={c} page="contact" />)).not.toContain("Informações gama");
    c.sections.orderInfo = null;
    expect(renderToStaticMarkup(<Storefront config={c} page="home" />)).not.toContain("order-info-title");
  });

  it("tenant genérico também mostra as informações dos pedidos na home", () => {
    const c = tenantA();
    c.sections.orderInfo = { heading: "Info A", paragraphs: ["Texto A."], closing: null };
    const home = renderToStaticMarkup(<Storefront config={c} page="home" />);
    expect(home).toContain("Info A");
    expect(home).toContain("Texto A.");
  });

  it("botão do WhatsApp usa o ícone (SVG decorativo) no lugar do selo 'ZAP'", () => {
    const o = out();
    expect(o).toMatch(/<i class="zap" aria-hidden="true"><svg class="zap-icone"/);
    expect(o).not.toContain(">ZAP<");
  });

  it("cardápio vazio orienta o usuário", () => {
    const c = tenantC();
    c.products.forEach((p) => (p.status = "DRAFT"));
    expect(html(c)).toContain("O cardápio ainda está sendo preparado.");
  });

  it("sem marca fixa: tenant genérico não recebe nada da família nem do outro tenant", () => {
    const a = html(tenantA());
    expect(a).not.toContain('class="site cc"');
    expect(a).not.toContain("Gama");
    const c = out();
    expect(c).not.toContain("Alfa");
    expect(c).toContain("--c-accent:#9C2A14");
    expect(c).toContain("var(--font-big-shoulders)");
  });
});

describe("ProductCard variantes (caixa-carimbo)", () => {
  const product = { ...tenantA().products[0]!, fillingColor: "#7C8A3C" };
  const opts = { ink: "#1C1511", paper: "#EBD7B0" };
  const render = (variant: "talao" | "etiqueta" | "bandeja") =>
    renderToStaticMarkup(
      <ProductCardCaixa product={product} whatsappE164="5511911111111" variant={variant} pricePending="R$ —" textOptions={opts} />,
    );

  it.each(["talao", "etiqueta", "bandeja"] as const)("%s mostra nome, preço e link com nome acessível", (v) => {
    const out = render(v);
    expect(out).toContain("Item Alfa Um");
    expect(out).toContain("/ unidade");
    expect(out).toContain('href="/encomendar?sabor=item-1"');
    expect(out).toContain('aria-label="Pedir Item Alfa Um"');
    expect(out).not.toContain("wa.me");
  });

  it("usa texto pendente quando não há preço e omite link sem número", () => {
    const out = renderToStaticMarkup(
      <ProductCardCaixa product={{ ...product, priceCents: null }} whatsappE164={null} variant="talao" pricePending="R$ —" textOptions={opts} />,
    );
    expect(out).toContain("R$ —");
    expect(out).not.toContain("wa.me");
  });

  it("etiqueta escolhe texto claro em fundo escuro e escuro em fundo claro", () => {
    const dark = renderToStaticMarkup(
      <ProductCardCaixa product={{ ...product, fillingColor: "#4A4424" }} whatsappE164={null} variant="etiqueta" textOptions={opts} />,
    );
    expect(dark).toContain("color:#EBD7B0");
    const light = renderToStaticMarkup(
      <ProductCardCaixa product={{ ...product, fillingColor: "#F1B52E" }} whatsappE164={null} variant="etiqueta" textOptions={opts} />,
    );
    expect(light).toContain("color:#1C1511");
  });

  it("bandeja usa legenda curta, sem descrição, com link acessível", () => {
    const out = render("bandeja");
    expect(out).not.toContain("Descrição alfa");
    expect(out).toContain(">Pedir<");
    expect(out).toContain("<small>/ unidade</small>"); // preço em uma linha, unidade pequena
  });

  it("bandeja desenha a marca do sabor com a cor do produto", () => {
    expect(render("bandeja")).toContain("--m:#7C8A3C");
  });
});

describe("ilustração e CTA", () => {
  it("Tray principal é role=img; a pequena é decorativa e sem fita", () => {
    const big = renderToStaticMarkup(
      <Tray cells={[0, -1]} fillings={["#111111"]} ariaLabel="Rótulo" emptyLabel="vazio" ribbon="fita" />,
    );
    expect(big).toContain('role="img"');
    expect(big).toContain('aria-label="Rótulo"');
    expect(big).toContain("fita");
    const small = renderToStaticMarkup(<Tray cells={[0]} fillings={[]} ariaLabel="" small ribbon="fita" />);
    expect(small).toContain('aria-hidden="true"');
    expect(small).not.toContain("fita");
  });

  it("WhatsAppButton: link ativo com número, botão aria-disabled sem número", () => {
    const on = renderToStaticMarkup(<WhatsAppButton e164="5511900000000" message="Oi" label="Pedir" disabledNote="nota" />);
    expect(on).toContain('href="https://wa.me/5511900000000?text=Oi"');
    expect(on).not.toContain("nota");
    const off = renderToStaticMarkup(<WhatsAppButton e164={null} message="Oi" label="Pedir" disabledNote="nota" />);
    expect(off).toContain("aria-disabled");
    expect(off).toContain("nota");
    expect(off).not.toContain("href");
  });
});

describe("contraste", () => {
  const opts = { ink: "#1C1511", paper: "#EBD7B0" };
  it("calcula razão WCAG e escolhe a melhor opção", () => {
    expect(contrastRatio("#000000", "#FFFFFF")).toBeCloseTo(21, 0);
    expect(pickTextColor("#4A4424", opts).color).toBe("#EBD7B0");
    expect(pickTextColor("#F1B52E", opts).color).toBe("#1C1511");
    expect(pickTextColor("#4A4424", opts).ratio).toBeGreaterThanOrEqual(4.5);
  });
});

describe("BrandLink", () => {
  it("sem logo mostra o nome em texto", () => {
    const o = renderToStaticMarkup(<BrandLink config={tenantC()} />);
    expect(o).toContain("Forneria Gama Teste");
    expect(o).not.toContain("<img");
  });
  it("com logo usa alt = nome, dimensões explícitas e link para /", () => {
    const c = tenantC();
    c.theme.logoUrl = "/brand/x.webp";
    const o = renderToStaticMarkup(<BrandLink config={c} />);
    expect(o).toContain('alt="Forneria Gama Teste"');
    expect(o).toContain('width="64"');
    expect(o).toContain('height="64"');
    expect(o).toContain('href="/"');
  });
});

describe("themeVars (caixa-carimbo)", () => {
  it("expõe tokens opcionais e mapeia fontes auto-hospedadas", () => {
    const v = themeVars(tenantC()) as Record<string, string>;
    expect(v["--c-accent"]).toBe("#9C2A14");
    expect(v["--c-surface-dark"]).toBe("#2A1D15");
    expect(v["--f-heading"]).toContain("--font-big-shoulders");
    expect(v["--f-body"]).toContain("--font-bitter");
  });

  it("tema genérico não define tokens opcionais e preserva família CSS desconhecida", () => {
    const v = themeVars(tenantA()) as Record<string, string>;
    expect(v["--c-accent"]).toBeUndefined();
    expect(v["--f-heading"]).toBe("serif");
  });
});
