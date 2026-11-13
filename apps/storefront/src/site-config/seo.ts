import type { Metadata } from "next";
import type { SiteConfig } from "./schema";
import { isIndexable } from "./validate";
import { publicUrl } from "./base-path";

export type PageKey = "home" | "cardapio" | "encomendar" | "contato";

/** Rotas estáveis do storefront (docs/25). */
export const PAGE_PATHS: Record<PageKey, string> = {
  home: "/",
  cardapio: "/cardapio",
  encomendar: "/encomendar",
  contato: "/contato",
};

function defaults(config: SiteConfig, page: PageKey): { title: string; description: string } {
  const name = config.identity.displayName;
  switch (page) {
    case "home":
      return { title: config.seo.title, description: config.seo.description };
    case "cardapio":
      return { title: `Cardápio · ${name}`, description: `Sabores e tamanhos de caixa da ${name}.` };
    case "encomendar":
      return {
        title: `Encomendar · ${name}`,
        description: `Monte sua encomenda da ${name} e envie a mensagem pelo WhatsApp. O pedido não reserva produtos.`,
      };
    case "contato":
      return { title: `Contato · ${name}`, description: `Horário, retirada, entrega e como encomendar na ${name}.` };
  }
}

/** Metadados por página: título/descrição próprios (config.seo.pages) ou derivados; noindex em demo. */
export function pageMetadata(config: SiteConfig, page: PageKey): Metadata {
  const custom = page === "home" ? null : config.seo.pages[page];
  const { title, description } = custom ?? defaults(config, page);
  const canonical = config.seo.canonicalUrl
    ? `${config.seo.canonicalUrl.replace(/\/$/, "")}${PAGE_PATHS[page] === "/" ? "" : PAGE_PATHS[page]}`
    : undefined;
  return {
    title: config.isDemo ? `[Demonstração] ${title}` : title,
    description,
    robots: isIndexable(config) ? { index: true, follow: true } : { index: false, follow: false },
    icons: config.theme.logoUrl ? { icon: publicUrl(config.theme.logoUrl) } : undefined,
    alternates: canonical ? { canonical } : undefined,
  };
}
