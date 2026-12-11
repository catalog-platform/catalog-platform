import type { Category, Product, SiteConfig } from "./schema";

export function formatPrice(cents: number): string {
  return new Intl.NumberFormat("pt-BR", { style: "currency", currency: "BRL" }).format(cents / 100);
}

/** Link de conversa no WhatsApp. É apenas contato: não registra pedido nem reserva estoque. */
export function whatsappLink(e164: string, message: string): string {
  return `https://wa.me/${e164}?text=${encodeURIComponent(message)}`;
}

export function productMessage(productName: string): string {
  return `Olá! Gostaria de saber mais sobre ${productName}.`;
}

export interface MenuSection {
  category: Category;
  products: Product[];
}

/** Seções do cardápio: só categorias ativas com produtos publicados, na ordem configurada. */
export function menuSections(config: SiteConfig): MenuSection[] {
  return config.categories
    .filter((c) => c.active)
    .sort((a, b) => a.sortOrder - b.sortOrder)
    .map((category) => ({
      category,
      products: config.products.filter((p) => p.status === "PUBLISHED" && p.categoryKeys.includes(category.key)),
    }))
    .filter((s) => s.products.length > 0);
}

/** "5547988202888" -> "(47) 98820-2888" (Brasil, 10 ou 11 dígitos); outros formatos: "+dígitos". Pura. */
export function formatPhone(e164: string): string {
  const m = /^55(\d{2})(\d{4,5})(\d{4})$/.exec(e164);
  return m ? `(${m[1]}) ${m[2]}-${m[3]}` : `+${e164}`;
}

/** "@perfil" a partir de https://www.instagram.com/perfil/; qualquer outra URL vira só "Instagram". */
export function instagramHandle(url: string): string {
  try {
    const u = new URL(url);
    const host = u.hostname.toLowerCase();
    if (host === "instagram.com" || host === "www.instagram.com") {
      const first = u.pathname.split("/").filter(Boolean)[0];
      if (first && /^[A-Za-z0-9._]+$/.test(first)) return `@${first}`;
    }
  } catch {
    /* URL inválida: cai no rótulo genérico */
  }
  return "Instagram";
}

/** Texto com "\n" vira lista de linhas (títulos em várias linhas). */
export function splitLines(text: string): string[] {
  return text.split("\n");
}

/** Mensagem do CTA principal: a mensagem pré-montada do tenant, ou o texto genérico. */
export function orderMessageText(config: SiteConfig): string {
  const lines = config.order.messageLines;
  return lines.length ? lines.join("\n") : "Olá! Gostaria de fazer uma encomenda.";
}

export function heroTitleLines(config: SiteConfig): string[] {
  return config.hero.titleLines.length ? config.hero.titleLines : [config.identity.displayName];
}

/** Destaque sazonal ligado (sections.seasonal presente e enabled); null quando o tenant não usa. */
export function activeSeasonal(config: SiteConfig) {
  const s = config.sections.seasonal;
  return s && s.enabled ? s : null;
}

/** Grade de pontos de uma caixa: até 36 em proporção 4:3; acima disso, 10 colunas. */
export function dotsGrid(count: number): { cols: number; rows: number; small: boolean } {
  const cols = count <= 36 ? Math.max(1, Math.ceil(Math.sqrt((count * 4) / 3))) : 10;
  return { cols, rows: Math.ceil(count / cols), small: count > 36 };
}
