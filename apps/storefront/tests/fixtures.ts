import type { SiteConfig } from "@/site-config/schema";

/** Fixtures fictícias de teste. Dois tenants distintos, com slugs/produtos parecidos de propósito. */
export function tenantA(): SiteConfig {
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

export function tenantB(): SiteConfig {
  const a = tenantA();
  return {
    ...a,
    tenantKey: "tenant-b",
    identity: { displayName: "Casa Beta Teste", tagline: null },
    theme: { ...a.theme, colors: { ...a.theme.colors, primary: "#aa0000" } },
    contact: { ...a.contact, whatsappE164: null, hours: null },
    categories: [{ key: "salgados", name: "Salgados Beta", sortOrder: 1, active: true }],
    products: [
      { ...a.products[0]!, name: "Item Beta Um", description: "Descrição beta", priceCents: 990 },
    ],
  };
}
