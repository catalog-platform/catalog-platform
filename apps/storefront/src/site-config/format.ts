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
