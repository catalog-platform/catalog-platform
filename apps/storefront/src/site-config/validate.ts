import { effectiveFillings, MIN_TEXT_CONTRAST, pickTextColor, textOptions } from "./theme";
import { MESSAGE_MARKERS } from "./order";
import { seoIssues } from "./seo";
import { siteConfigSchema, type SiteConfig } from "./schema";

export type ValidationResult =
  | { ok: true; config: SiteConfig }
  | { ok: false; errors: string[] };

const PLACEHOLDER = /\[[^\]]+\]/;

/** Arquivo interno: começa com "/" mas não é URL protocol-relative ("//host") nem contém barra invertida. */
function isInternalPath(url: string): boolean {
  return url.startsWith("/") && !url.startsWith("//") && !url.includes("\\");
}

function duplicates(values: string[]): string[] {
  return values.filter((v, i) => values.indexOf(v) !== i);
}

function collectStrings(value: unknown, out: string[] = []): string[] {
  if (typeof value === "string") out.push(value);
  else if (Array.isArray(value)) value.forEach((v) => collectStrings(v, out));
  else if (value && typeof value === "object") Object.values(value).forEach((v) => collectStrings(v, out));
  return out;
}

/** Validação estrutural e de integridade referencial. Aceita rascunhos e demonstrações. */
export function validateSiteConfig(input: unknown): ValidationResult {
  const parsed = siteConfigSchema.safeParse(input);
  if (!parsed.success) {
    return {
      ok: false,
      errors: parsed.error.issues.map((i) => `${i.path.join(".") || "(raiz)"}: ${i.message}`),
    };
  }
  const config = parsed.data;
  const errors: string[] = [];

  duplicates(config.categories.map((c) => c.key)).forEach((k) => errors.push(`categories: chave duplicada "${k}".`));
  duplicates(config.products.map((p) => p.key)).forEach((k) => errors.push(`products: chave duplicada "${k}".`));
  duplicates(config.products.map((p) => p.slug)).forEach((s) => errors.push(`products: slug duplicado "${s}".`));

  duplicates(config.boxSizes.map((b) => b.key)).forEach((k) => errors.push(`boxSizes: chave duplicada "${k}".`));
  const text = textOptions(config);
  const lowContrast = (where: string, color: string) => {
    if (pickTextColor(color, text).ratio < MIN_TEXT_CONTRAST) {
      errors.push(`${where}: cor ${color} não permite contraste mínimo ${MIN_TEXT_CONTRAST}:1 com a tinta (theme.colors.primary) nem com o papel (theme.colors.paper).`);
    }
  };
  config.theme.colors.fillings.forEach((c, i) => lowContrast(`theme.colors.fillings[${i}]`, c));
  config.products.forEach((p) => p.fillingColor && lowContrast(`products.${p.key}.fillingColor`, p.fillingColor));
  const fillingCount = effectiveFillings(config).length;
  config.hero.tray?.cells.forEach((c, i) => {
    if (c >= fillingCount) errors.push(`hero.tray.cells[${i}]: índice ${c} fora de theme.colors.fillings (${fillingCount} cores).`);
  });

  duplicates(config.order.fulfillmentOptions.map((o) => o.key)).forEach((k) =>
    errors.push(`order.fulfillmentOptions: chave duplicada "${k}".`),
  );
  const { timeStepMinutes: step, timeRange } = config.order;
  if (60 % step !== 0 && step % 60 !== 0) {
    errors.push(`order.timeStepMinutes: ${step} precisa dividir 60 ou ser múltiplo de 60 (ex.: 10, 15, 30, 60).`);
  }
  if (timeRange.start >= timeRange.end) errors.push("order.timeRange: start precisa ser anterior a end.");
  duplicates(config.order.timeSlots).forEach((t) => errors.push(`order.timeSlots: horário duplicado "${t}".`));
  (config.order.messageTemplate?.match(/\{[^}]*\}/g) ?? [])
    .filter((m) => !MESSAGE_MARKERS.includes(m.slice(1, -1)))
    .forEach((m) => errors.push(`order.messageTemplate: marcador desconhecido ${m}.`));
  const productKeys = new Set(config.products.map((p) => p.key));
  config.home.highlightKeys.forEach((k) => {
    if (!productKeys.has(k)) errors.push(`home.highlightKeys: produto inexistente "${k}".`);
  });

  const categoryKeys = new Set(config.categories.map((c) => c.key));
  for (const p of config.products) {
    for (const ck of p.categoryKeys) {
      if (!categoryKeys.has(ck)) errors.push(`products.${p.key}: categoria inexistente "${ck}".`);
    }
  }

  return errors.length ? { ok: false, errors } : { ok: true, config };
}

/**
 * Regras extras para publicação. Falha se o conteúdo ainda for demonstração,
 * contiver placeholders ou não tiver o mínimo público obrigatório.
 */
export function publishErrors(config: SiteConfig): string[] {
  const errors: string[] = [];
  if (config.isDemo) errors.push("isDemo=true: configuração de demonstração não pode ser publicada.");
  if (!config.publishable) errors.push("publishable=false: conteúdo sem aprovação comercial do cliente.");
  if (collectStrings(config).some((s) => PLACEHOLDER.test(s))) {
    errors.push("Há placeholders no formato [...] na configuração.");
  }
  if (!config.contact.whatsappE164) errors.push("contact.whatsappE164 obrigatório para publicação.");
  if (!config.identity.tagline) errors.push("identity.tagline obrigatório para publicação.");
  if (!config.seo.canonicalUrl) errors.push("seo.canonicalUrl obrigatório para publicação.");
  const share = config.seo.shareImageUrl;
  if (share && !isInternalPath(share)) errors.push("seo.shareImageUrl: deve ser arquivo interno (/...).");
  errors.push(...seoIssues(config));

  const published = config.products.filter((p) => p.status === "PUBLISHED");
  if (published.length === 0) errors.push("Nenhum produto PUBLISHED.");
  for (const p of published) {
    if (p.priceCents === null) errors.push(`products.${p.key}: priceCents obrigatório quando PUBLISHED.`);
    if (!p.imageUrl) errors.push(`products.${p.key}: foto autorizada obrigatória.`);
    else if (!isInternalPath(p.imageUrl)) {
      errors.push(`products.${p.key}: imagem deve ser arquivo interno (/...); hosts remotos não são autorizados.`);
    }
    const visible = p.categoryKeys.some((ck) => config.categories.some((c) => c.key === ck && c.active));
    if (!visible) errors.push(`products.${p.key}: precisa de ao menos uma categoria ativa, senão não aparece no cardápio.`);
  }
  for (const [field, url] of [
    ["theme.logoUrl", config.theme.logoUrl],
    ["theme.heroImageUrl", config.theme.heroImageUrl],
  ] as const) {
    if (url && !isInternalPath(url)) errors.push(`${field}: deve ser arquivo interno (/...).`);
  }
  return errors;
}

export { isIndexable } from "./indexable";
