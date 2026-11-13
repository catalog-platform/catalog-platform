import { siteConfigSchema, type SiteConfig, type SiteConfigInput } from "@/site-config/schema";

/** Fixtures fictícias de teste. Dois tenants distintos, com slugs/produtos parecidos de propósito. */
/** Config no formato antigo (sem campos da F1-02), para provar retrocompatibilidade. */
export function legacyTenantA(): SiteConfigInput {
  return {
    schemaVersion: 1,
    isDemo: false,
    publishable: true,
    tenantKey: "tenant-a",
    identity: { displayName: "Loja Alfa Teste", tagline: "Slogan alfa de teste" },
    theme: {
      colors: { primary: "#112233", secondary: "#445566", background: "#ffffff", text: "#000000" },
      logoUrl: null,
      heroImageUrl: null,
      fontHeading: "serif",
      fontBody: "sans-serif",
    },
    navigation: [{ label: "Início", href: "/" }],
    contact: {
      whatsappE164: "5511911111111",
      instagramUrl: null,
      publicAddress: null,
      hours: "Seg a sex, 9h às 17h",
      orderMethod: "WHATSAPP_CONTACT_ONLY",
    },
    categories: [
      { key: "salgados", name: "Salgados Alfa", sortOrder: 20, active: true },
      { key: "doces", name: "Doces Alfa", sortOrder: 10, active: true },
      { key: "inativa", name: "Categoria Inativa", sortOrder: 5, active: false },
    ],
    products: [
      {
        key: "item-1",
        name: "Item Alfa Um",
        slug: "item-1",
        description: "Descrição alfa",
        priceCents: 1250,
        unitLabel: "unidade",
        imageUrl: "/fotos/alfa.jpg",
        categoryKeys: ["salgados"],
        status: "PUBLISHED",
        availabilityMode: "MadeToOrder",
        trackStock: false,
      },
      {
        key: "item-rascunho",
        name: "Rascunho Alfa",
        slug: "item-rascunho",
        description: null,
        priceCents: null,
        unitLabel: "unidade",
        imageUrl: null,
        categoryKeys: ["doces"],
        status: "DRAFT",
        availabilityMode: "MadeToOrder",
        trackStock: false,
      },
    ],
    seo: { title: "Alfa", description: "Descrição SEO alfa", canonicalUrl: "https://alfa.example.com" },
  };
}

export function tenantA(): SiteConfig {
  return siteConfigSchema.parse(legacyTenantA());
}

export function tenantB(): SiteConfig {
  const a = legacyTenantA();
  return siteConfigSchema.parse({
    ...a,
    tenantKey: "tenant-b",
    identity: { displayName: "Casa Beta Teste", tagline: null },
    theme: { ...a.theme, colors: { ...a.theme.colors, primary: "#aa0000" } },
    contact: { ...a.contact, whatsappE164: null, hours: null },
    categories: [{ key: "salgados", name: "Salgados Beta", sortOrder: 1, active: true }],
    products: [{ ...a.products[0]!, name: "Item Beta Um", description: "Descrição beta", priceCents: 990 }],
  });
}

/** Tenant na família caixa-carimbo, com produtos, WhatsApp e todos os campos novos. Marca fictícia "Gama". */
export function caixaInput(): SiteConfigInput {
  const base = legacyTenantA();
  return {
    ...base,
    tenantKey: "tenant-gama",
    identity: { displayName: "Forneria Gama Teste", tagline: "Slogan gama de teste" },
    theme: {
      family: "caixa-carimbo",
      colors: {
        primary: "#1C1511",
        secondary: "#E8842B",
        background: "#C99B63",
        text: "#1C1511",
        accent: "#9C2A14",
        surfaceDark: "#2A1D15",
        paper: "#EBD7B0",
        highlight: "#F1B52E",
        fillings: ["#7C8A3C", "#D9593C", "#F1B52E", "#4A4424"],
      },
      logoUrl: null,
      heroImageUrl: null,
      fontHeading: "Big Shoulders Display",
      fontBody: "Bitter",
    },
    navigation: [
      { label: "Cardápio", href: "/#cardapio" },
      { label: "Caixas", href: "/#caixas" },
      { label: "Encomendar", href: "/#encomendar" },
      { label: "Contato", href: "/#contato" },
    ],
    contact: {
      whatsappE164: "5511922223333",
      instagramUrl: null,
      publicAddress: "Rua Gama, 10 (fictício)",
      hours: "Ter a sáb, 9h às 17h",
      deliveryInfo: "Retirada na loja (fictício)",
      orderMethod: "WHATSAPP_CONTACT_ONLY",
    },
    hero: {
      kicker: "Kicker gama",
      titleLines: ["Título gama um.", "Título gama dois."],
      lede: "Lede gama de teste.",
      ctaLabel: "Montar caixa gama",
      secondaryLabel: "Ver sabores gama",
      illustrationCaption: "Legenda gama.",
      ribbon: "Fita gama",
      stamp: { arcText: "ARCO GAMA ·", centerText: "GAMA", footText: "rodapé gama" },
      tray: { cells: [0, 1, 2, 3, 1, -1, 2, 0], emptyLabel: "vazio gama", ariaLabel: "Bandeja gama de teste" },
    },
    sections: {
      menu: { heading: "Menu gama\nem duas linhas", intro: "Intro menu gama." },
      sizes: { heading: "Tamanhos gama", intro: "Intro tamanhos gama.", note: "Nota gama." },
      order: { heading: "Pedido gama" },
      contact: { heading: "Remetente gama" },
    },
    order: {
      comandaLabel: "Comanda gama ____",
      steps: [
        { title: "Passo gama 1", text: "Texto passo gama 1." },
        { title: "Passo gama 2", text: "Texto passo gama 2." },
      ],
      messageHeading: "Mensagem gama",
      messageLines: ["Olá gama!", "Quantidade: ____"],
      caption: "Legenda da caixa gama.",
    },
    boxSizes: [
      { key: "meia", label: "meia gama", count: 6 },
      { key: "cento", label: "cento gama", count: 100 },
    ],
    categories: [
      { key: "trad", name: "Categoria Talão Gama", sortOrder: 10, active: true, description: "Descrição categoria gama.", layout: "talao" },
      { key: "esp", name: "Categoria Etiquetas Gama", sortOrder: 20, active: true, layout: "etiquetas" },
      { key: "mini", name: "Categoria Bandeja Gama", sortOrder: 30, active: true, layout: "bandeja" },
      { key: "doce", name: "Categoria Prosa Gama", sortOrder: 40, active: true, layout: "prosa" },
    ],
    products: [
      ...(["trad", "esp", "mini", "doce"] as const).flatMap((cat, ci) =>
        [1, 2].map((n) => ({
          key: `${cat}-${n}`,
          name: `Produto ${cat} ${n} Gama`,
          slug: `${cat}-${n}`,
          description: n === 1 ? `Descrição ${cat} ${n} gama` : null,
          priceCents: 500 * (ci + 1) + n,
          unitLabel: "unidade",
          imageUrl: "/fotos/gama.jpg",
          fillingColor: n === 1 ? "#7C8A3C" : null,
          categoryKeys: [cat],
          status: "PUBLISHED" as const,
          availabilityMode: "MadeToOrder" as const,
          trackStock: false,
        })),
      ),
      {
        key: "rascunho-gama",
        name: "Rascunho Gama",
        slug: "rascunho-gama",
        description: null,
        priceCents: null,
        unitLabel: "unidade",
        imageUrl: null,
        categoryKeys: ["trad"],
        status: "DRAFT" as const,
        availabilityMode: "MadeToOrder" as const,
        trackStock: false,
      },
    ],
    seo: { title: "Gama", description: "Descrição SEO gama", canonicalUrl: "https://gama.example.com" },
  };
}

export function tenantC(): SiteConfig {
  return siteConfigSchema.parse(caixaInput());
}
