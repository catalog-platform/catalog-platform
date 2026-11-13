import { z } from "zod";

const hexColor = z.string().regex(/^#[0-9a-fA-F]{6}$/, "Use cor hexadecimal no formato #RRGGBB.");
/** Apenas caminho interno ou https. Bloqueia javascript:, data:, http: e protocol-relative (//). */
const safeHref = z
  .string()
  .regex(/^(\/(?!\/)[^\s]*|https:\/\/[^\s]+)$/, "Link deve ser interno (/...) ou https://.");
const key = z.string().regex(/^[a-z0-9]+(-[a-z0-9]+)*$/, "Chave estável em kebab-case.");
/** Texto opcional: ausente ou null = não exibir. */
const optText = z.string().min(1).nullable().default(null);

/**
 * schemaVersion segue 1: todos os campos adicionados na F1-02 são opcionais com default,
 * então configs antigas continuam válidas (docs/25).
 */
export const siteConfigSchema = z.object({
  schemaVersion: z.literal(1),
  isDemo: z.boolean(),
  publishable: z.boolean(),
  tenantKey: key,
  identity: z.object({
    displayName: z.string().min(1),
    tagline: z.string().nullable(),
  }),
  theme: z.object({
    /** Família visual: "generic" (neutra) ou "caixa-carimbo" (direção A). */
    family: z.enum(["generic", "caixa-carimbo"]).default("generic"),
    colors: z.object({
      primary: hexColor,
      secondary: hexColor,
      background: hexColor,
      text: hexColor,
      /** Opcionais da família caixa-carimbo: carimbo, interior escuro, papel de talão, faixa de destaque. */
      accent: hexColor.nullable().default(null),
      surfaceDark: hexColor.nullable().default(null),
      paper: hexColor.nullable().default(null),
      highlight: hexColor.nullable().default(null),
      /** Cor por recheio/sabor, usada nas marcas das ilustrações. */
      fillings: z.array(hexColor).max(8).default([]),
    }),
    logoUrl: safeHref.nullable(),
    heroImageUrl: safeHref.nullable(),
    fontHeading: z.string().min(1),
    fontBody: z.string().min(1),
  }),
  navigation: z.array(z.object({ label: z.string().min(1), href: safeHref })),
  contact: z.object({
    whatsappE164: z
      .string()
      .regex(/^\d{10,15}$/, "Somente dígitos com DDI, ex.: 5511999999999.")
      .nullable(),
    instagramUrl: safeHref.nullable(),
    publicAddress: z.string().nullable(),
    hours: z.string().nullable(),
    /** Retirada / entrega / área atendida. */
    deliveryInfo: optText,
    orderMethod: z.literal("WHATSAPP_CONTACT_ONLY"),
  }),
  hero: z
    .object({
      kicker: optText,
      /** Linhas do título (h1). Vazio = nome de exibição. */
      titleLines: z.array(z.string().min(1)).max(4).default([]),
      lede: optText,
      ctaLabel: z.string().min(1).default("Chamar no WhatsApp"),
      ctaDisabledNote: z.string().min(1).default("ativa quando o número for aprovado"),
      secondaryLabel: optText,
      illustrationCaption: optText,
      ribbon: optText,
      stamp: z
        .object({ arcText: z.string().min(1), centerText: z.string().min(1), footText: optText })
        .nullable()
        .default(null),
      /** Bandeja ilustrada de 4 colunas. cells: índice em theme.colors.fillings; -1 = casa vazia. */
      tray: z
        .object({
          cells: z.array(z.number().int().min(-1).max(7)).min(1).max(12),
          emptyLabel: optText,
          ariaLabel: z.string().min(1),
        })
        .nullable()
        .default(null),
    })
    .prefault({}),
  sections: z
    .object({
      menu: z.object({ heading: z.string().min(1).default("Cardápio"), intro: optText, note: optText }).prefault({}),
      sizes: z
        .object({ heading: z.string().min(1).default("Tamanhos"), intro: optText, note: optText })
        .prefault({}),
      order: z.object({ heading: z.string().min(1).default("Como encomendar") }).prefault({}),
      contact: z.object({ heading: z.string().min(1).default("Contato e encomendas") }).prefault({}),
    })
    .prefault({}),
  order: z
    .object({
      comandaLabel: z.string().min(1).default("Comanda Nº ____"),
      steps: z
        .array(z.object({ title: z.string().min(1), text: z.string().min(1) }))
        .max(6)
        .default([]),
      messageHeading: optText,
      /** Linhas da mensagem pré-montada; também viram o texto do link de WhatsApp. */
      messageLines: z.array(z.string().min(1)).max(8).default([]),
      caption: optText,
    })
    .prefault({}),
  boxSizes: z
    .array(z.object({ key, label: z.string().min(1), count: z.number().int().min(1).max(500) }))
    .max(6)
    .default([]),
  categories: z.array(
    z.object({
      key,
      name: z.string().min(1),
      sortOrder: z.number().int(),
      active: z.boolean(),
      description: optText,
      /** Forma de exibição na família caixa-carimbo; "lista" cai no talão. */
      layout: z.enum(["lista", "talao", "etiquetas", "bandeja", "prosa"]).default("lista"),
    }),
  ),
  products: z.array(
    z.object({
      key,
      name: z.string().min(1),
      slug: key,
      description: z.string().nullable(),
      priceCents: z.number().int().nonnegative().nullable(),
      unitLabel: z.string().min(1),
      imageUrl: safeHref.nullable(),
      fillingColor: hexColor.nullable().default(null),
      categoryKeys: z.array(key),
      status: z.enum(["DRAFT", "PUBLISHED", "ARCHIVED"]),
      availabilityMode: z.enum(["MadeToOrder", "InStock"]),
      trackStock: z.boolean(),
    }),
  ),
  seo: z.object({
    title: z.string().min(1),
    description: z.string().min(1),
    canonicalUrl: z
      .string()
      .regex(/^https:\/\/[^\s/]+(\/[^\s]*)?$/, "Canonical deve ser uma URL https:// absoluta.")
      .nullable(),
  }),
});

export type SiteConfig = z.output<typeof siteConfigSchema>;
export type SiteConfigInput = z.input<typeof siteConfigSchema>;
export type Product = SiteConfig["products"][number];
export type Category = SiteConfig["categories"][number];
