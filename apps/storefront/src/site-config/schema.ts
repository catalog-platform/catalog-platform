import { z } from "zod";

const hexColor = z.string().regex(/^#[0-9a-fA-F]{6}$/, "Use cor hexadecimal no formato #RRGGBB.");
/** Apenas caminho interno ou https. Bloqueia javascript:, data:, http: e protocol-relative (//). */
const safeHref = z
  .string()
  .regex(/^(\/(?!\/)[^\s]*|https:\/\/[^\s]+)$/, "Link deve ser interno (/...) ou https://.");
const key = z.string().regex(/^[a-z0-9]+(-[a-z0-9]+)*$/, "Chave estável em kebab-case.");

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
    colors: z.object({
      primary: hexColor,
      secondary: hexColor,
      background: hexColor,
      text: hexColor,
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
    orderMethod: z.literal("WHATSAPP_CONTACT_ONLY"),
  }),
  categories: z.array(
    z.object({
      key,
      name: z.string().min(1),
      sortOrder: z.number().int(),
      active: z.boolean(),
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

export type SiteConfig = z.infer<typeof siteConfigSchema>;
export type Product = SiteConfig["products"][number];
export type Category = SiteConfig["categories"][number];
