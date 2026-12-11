import { z } from "zod";

const hexColor = z.string().regex(/^#[0-9a-fA-F]{6}$/, "Use cor hexadecimal no formato #RRGGBB.");
/** Apenas caminho interno ou https. Bloqueia javascript:, data:, http: e protocol-relative (//). */
const safeHref = z
  .string()
  .regex(/^(\/(?!\/)[^\s]*|https:\/\/[^\s]+)$/, "Link deve ser interno (/...) ou https://.");
const key = z.string().regex(/^[a-z0-9]+(-[a-z0-9]+)*$/, "Chave estável em kebab-case.");
/**
 * Valida e normaliza a URL canônica: https, sem espaços, query, hash, usuário/senha nem "//" no caminho.
 * Devolve origem (host em minúsculas, sem porta padrão) + caminho sem barra final.
 */
export function parseCanonicalUrl(v: string): { ok: true; value: string } | { ok: false; error: string } {
  const bad = (error: string) => ({ ok: false as const, error });
  if (!v.startsWith("https://") || /\s/.test(v)) return bad("Canonical deve ser uma URL https:// absoluta, sem espaços.");
  if (v.includes("?") || v.includes("#")) return bad("Canonical não pode ter query (?) nem hash (#).");
  if (v.includes(String.fromCharCode(92))) return bad("Canonical não pode ter barra invertida.");
  let u: URL;
  try {
    u = new URL(v);
  } catch {
    return bad("Canonical inválido.");
  }
  if (u.username || u.password) return bad("Canonical não pode ter usuário ou senha.");
  if (!u.hostname) return bad("Canonical precisa de host.");
  if (u.pathname.includes("//")) return bad("Canonical não pode ter // no caminho.");
  return { ok: true, value: u.origin + u.pathname.replace(/\/+$/, "") };
}

/** Texto opcional: ausente ou null = não exibir. */
const optText = z.string().min(1).nullable().default(null);

/** Arquivo interno (/...), nunca URL remota nem protocol-relative. Fotos de produto só podem ser internas. */
const internalPath = z
  .string()
  .regex(/^\/(?!\/)[^\s\\]*$/, "Imagem deve ser um arquivo interno (/...), nunca uma URL remota.");

/**
 * Variante comercial de um produto (ex.: Mini e Grande da mesma torta; Individual e Coquetel da mesma empadinha).
 * Produto sem `variants` tem UMA variante implícita derivada de priceCents/unitLabel (ver product-variants.ts).
 */
export const productVariantSchema = z.object({
  key,
  /** Nome da variante na tela (ex.: "Mini", "Grande ≈ 1,5 kg"). */
  label: z.string().min(1),
  /** Descritor curto (ex.: "Mini", "Grande", "Individual", "Coquetel"): entra na mensagem do WhatsApp. */
  descriptor: z.string().min(1),
  /** Peso em texto livre, ex.: "≈ 50 g". Nunca calculado. */
  weightLabel: optText,
  /** Medida em texto livre, ex.: "forminha de ≈ 45 ml" (capacidade da forma, não peso final). */
  measureLabel: optText,
  /** Preço em centavos; nulo = ainda não definido ("Consulte"). Bloqueia publicação se PUBLISHED. */
  priceCents: z.number().int().nonnegative().nullable().default(null),
  /** Cor da variante (ex.: cor do pincel), só decorativa: vira uma bolinha ao lado do nome. O nome da cor sempre aparece em texto. */
  swatch: hexColor.nullable().default(null),
  /** Valor de exemplo (SÓ demonstração): aparece apenas com sections.menu.showExamplePrices e sempre rotulado. */
  examplePriceCents: z.number().int().nonnegative().nullable().default(null),
  unitLabel: z.string().min(1).default("unidade"),
  /** unit = por unidade; box = caixa; whole = peça inteira. */
  saleMode: z.enum(["unit", "box", "whole"]).default("unit"),
  /** Vendido somente em caixa fechada. */
  boxOnly: z.boolean().default(false),
  minQuantity: z.number().int().min(1).max(999).nullable().default(null),
  /** Entra nos atalhos "Somar caixa a" do montador (meia dúzia, dúzia...). A variante implícita sempre entra (comportamento antigo). */
  boxShortcuts: z.boolean().default(false),
  /** true = o limite é EXCLUSIVO ("acima de N": vale mais de N). false = "mínimo de N" (vale N). */
  minExclusive: z.boolean().default(false),
  /** true = o limite é só um AVISO no montador (a cliente confirma na conversa); false = bloqueia o envio. */
  minAdvisory: z.boolean().default(false),
  /** A restrição (caixa fechada, acima de N) é dita uma vez no cabeçalho da seção; o cartão mostra só preço e peso/medida. */
  restrictionOnCategory: z.boolean().default(false),
  /** Texto da restrição como a cliente escreveu, ex.: "caixas fechadas acima de 50 unidades". Sem ele, deriva do modo de venda e do mínimo. */
  restrictionLabel: optText,
  quantityStep: z.number().int().min(1).max(999).nullable().default(null),
  /** Quantidades de caixas fixas (ex.: [50, 100]); vazio = sem lista. */
  boxSizes: z.array(z.number().int().min(1).max(999)).max(8).default([]),
  /** Publicação da variante; só PUBLISHED aparece. */
  status: z.enum(["DRAFT", "PUBLISHED", "ARCHIVED"]).default("PUBLISHED"),
  /** Disponibilidade comercial: unavailable aparece, mas não entra no pedido. */
  availability: z.enum(["available", "unavailable"]).default("available"),
  note: optText,
});

/** Foto de produto: URL interna e texto alternativo obrigatório. */
export const productImageSchema = z.object({
  url: internalPath,
  alt: z.string().min(1, "Texto alternativo (alt) obrigatório."),
  /** O que a foto representa: o próprio item, a versão mini, a grande ou só ilustração. */
  represents: z.enum(["this", "variant-mini", "variant-grande", "illustrative"]).default("this"),
  caption: optText,
  /** Tamanhos responsivos da mesma foto (srcset): arquivos internos com a largura em pixels. Vazio = só `url`. */
  sources: z.array(z.object({ url: internalPath, width: z.number().int().positive().max(8000) })).max(4).default([]),
  /** Dimensões do arquivo `url` (evitam salto de layout); opcionais. */
  width: z.number().int().positive().max(8000).nullable().default(null),
  height: z.number().int().positive().max(8000).nullable().default(null),
});

/** Informações públicas AUTORIZADAS pela cliente. Nunca custos, receitas ou fichas internas completas. */
export const publicSpecSchema = z.object({
  composition: optText,
  allergens: optText,
  shelfLife: optText,
  notes: optText,
});

const pageSeo = z.object({ title: z.string().min(1), description: z.string().min(1) });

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
    /** Família visual: "generic" (neutra), "caixa-carimbo" (direção A, empadas) ou "glow" (mesma estrutura e componentes, linguagem de beleza/maquiagem). */
    family: z.enum(["generic", "caixa-carimbo", "glow"]).default("generic"),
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
      /** Areia: faixas, bordas suaves e fundo de bandejas (opcional; sem ela o tema deriva do fundo). */
      sand: hexColor.nullable().default(null),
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
    /** Nome de quem atende neste número (exibido no contato). */
    whatsappName: z.string().min(1).max(40).nullable().default(null),
    /** Outros WhatsApps que aparecem só na página de contato; a mensagem do pedido sempre vai para whatsappE164. */
    otherContacts: z
      .array(z.object({ name: z.string().min(1).max(40), whatsappE164: z.string().regex(/^\d{10,15}$/, "Somente dígitos com DDI, ex.: 5511999999999.") }))
      .max(5)
      .default([]),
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
      ctaLabel: z.string().min(1).default("Encomendar"),
      ctaDisabledNote: z.string().min(1).default("ativa quando o número for aprovado"),
      secondaryLabel: optText,
      illustrationCaption: optText,
      /** Foto real em moldura na home (família glow): arquivo interno, texto alternativo obrigatório. */
      image: productImageSchema.nullable().default(null),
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
      menu: z
        .object({
          heading: z.string().min(1).default("Cardápio"),
          intro: optText,
          note: optText,
          /** Demonstração: mostra examplePriceCents das variantes, sempre rotulado "(valor de exemplo)". Padrão: desligado. */
          showExamplePrices: z.boolean().default(false),
        })
        .prefault({}),
      sizes: z
        .object({ heading: z.string().min(1).default("Tamanhos"), intro: optText, note: optText })
        .prefault({}),
      order: z.object({ heading: z.string().min(1).default("Como encomendar") }).prefault({}),
      /** Página /encomendar (montador de pedido). */
      builder: z
        .object({ heading: z.string().min(1).default("Monte sua\nencomenda"), intro: optText })
        .prefault({}),
      contact: z.object({ heading: z.string().min(1).default("Contato e encomendas") }).prefault({}),
      /**
       * Destaque sazonal (ex.: "Cardápio de fim de ano"), opcional e retrocompatível: sem o campo (null, padrão) ou com
       * `enabled: false` nada aparece. Quando ligado, mostra um carimbo/etiqueta com o rótulo + CTA no hero da home,
       * acima do título do cardápio e no topo de /encomendar. Os textos são sempre do cliente (nunca fixos em componente).
       */
      /**
       * "Informações sobre os pedidos" na home (opcional, retrocompatível): antecedência, dias de pronta entrega etc.
       * Os textos são sempre do cliente, colados como ele enviou. Sem o campo (null) nada aparece.
       */
      orderInfo: z
        .object({
          heading: z.string().min(1).max(60),
          /** Parágrafos, na ordem. */
          paragraphs: z.array(z.string().min(1).max(400)).min(1).max(4),
          /** Fecho/agradecimento, em destaque abaixo dos parágrafos. */
          closing: optText,
        })
        .nullable()
        .default(null),
      seasonal: z
        .object({
          /** Liga/desliga sem apagar os textos. */
          enabled: z.boolean().default(true),
          /** Rótulo do carimbo, curto (ex.: "Cardápio de fim de ano"). */
          label: z.string().min(1).max(40),
          /** Frase curta sob o rótulo na home (sem datas nem promessas que o cliente não confirmou). */
          subtitle: optText,
          /** Texto do botão do destaque na home. */
          ctaLabel: z.string().min(1).max(40).default("Ver o cardápio"),
          /** Rota interna do botão (nunca link externo). */
          ctaHref: z
            .string()
            .regex(/^\/(?!\/)[^\s\\]*$/, "O link do destaque deve ser interno (/...).")
            .default("/cardapio"),
          /** Etiqueta pequena no item do menu que leva a `ctaHref` (ex.: "fim de ano"). Sem ele, o menu não muda. */
          navBadge: z.string().min(1).max(24).nullable().default(null),
          /** Linha curta no topo de /encomendar, junto do carimbo (ex.: "Escolha entre os sabores do cardápio de fim de ano."). */
          builderNote: optText,
        })
        .nullable()
        .default(null),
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
      /** Rótulo do botão "Enviar pelo WhatsApp" do montador. */
      whatsappLabel: z.string().min(1).default("Enviar pelo WhatsApp"),
      /** Substantivo do item vendido, usado em totais e validação ("Escolha ao menos uma empada"). */
      unitNoun: z
        .object({ singular: z.string().min(1), plural: z.string().min(1), oneText: optText })
        .default({ singular: "empada", plural: "empadas", oneText: "uma empada" }),
      /** Antecedência mínima, em horas, entre agora e a data/hora do pedido. 0 = sem exigência. */
      minLeadHours: z.number().int().min(0).max(24 * 60).default(0),
      /** Dias da semana sem encomenda (0 = domingo ... 6 = sábado). */
      blockedWeekdays: z.array(z.number().int().min(0).max(6)).max(6).default([]),
      /** Intervalo entre horários gerados, em minutos (5 a 120; divisor de 60 ou múltiplo de 60). */
      timeStepMinutes: z.number().int().min(5).max(120).default(30),
      /**
       * Faixa de horários gerados a cada timeStepMinutes (início e fim inclusivos). Valores técnicos padrão,
       * a confirmar com o horário real do cliente. Ignorada quando timeSlots está preenchido.
       */
      timeRange: z
        .object({
          start: z.string().regex(/^([01]\d|2[0-3]):[0-5]\d$/, "Horário no formato HH:MM.").default("08:00"),
          end: z.string().regex(/^([01]\d|2[0-3]):[0-5]\d$/, "Horário no formato HH:MM.").default("20:00"),
        })
        .prefault({}),
      /** Horários fixos ("15:00"). Se preenchido, tem prioridade sobre timeRange/timeStepMinutes. */
      timeSlots: z
        .array(z.string().regex(/^([01]\d|2[0-3]):[0-5]\d$/, "Horário no formato HH:MM."))
        .max(48)
        .default([]),
      /** "required" = data e horário obrigatórios (padrão); "none" = o montador não pergunta quando (combina-se na conversa). */
      scheduling: z.enum(["required", "none"]).default("required"),
      /** Retirada/entrega. Vazio = o montador não pergunta. */
      fulfillmentOptions: z
        .array(
          z.object({
            key,
            /** Rótulo na tela (pode levar "(exemplo)"). */
            label: z.string().min(1),
            /** Texto que entra na mensagem; sem ele, usa label. */
            messageLabel: optText,
            /** Entrega: ao escolher esta opção o montador pede endereço (texto ou CEP). Padrão: não pede. */
            requiresAddress: z.boolean().default(false),
          }),
        )
        .max(4)
        .default([]),
      /**
       * Modelo da mensagem do montador. Marcadores: {marca} {itens} {data} {hora} {entrega} {nome}
       * {observacoes} {total}. Linha cujos marcadores ficam todos vazios é omitida. Nulo = modelo padrão.
       */
      messageTemplate: z.string().min(1).max(1200).nullable().default(null),
    })
    .prefault({}),
  /**
   * Vocabulário e rótulos que dependem do ramo (docs/25). Os padrões reproduzem o site das empadas; outro tenant
   * troca o substantivo do item, os textos de busca e as etiquetas dos botões sem tocar no código.
   */
  labels: z
    .object({
      itemSingular: z.string().min(1).default("sabor"),
      itemPlural: z.string().min(1).default("sabores"),
      searchLabel: z.string().min(1).default("Buscar sabor"),
      searchPlaceholder: z.string().min(1).default("Ex.: frango"),
      categoryCta: z.string().min(1).default("Encomendar estes sabores"),
      /** Selo do botão principal ("PEDIDO"); nulo = botão sem selo. */
      orderTag: z.string().min(1).nullable().default("PEDIDO"),
      /** Selo do botão de WhatsApp ("ZAP"); nulo = botão sem selo. */
      whatsappTag: z.string().min(1).nullable().default("ZAP"),
      /** Selo do botão da página 404. */
      homeTag: z.string().min(1).nullable().default("INÍCIO"),
      notFoundTitle: z.string().min(1).default("Essa caixa\nestá vazia."),
      /** Palavra para "cardápio" nas mensagens ("Nenhum item no cardápio"). */
      menuNoun: z.string().min(1).default("cardápio"),
      menuEmpty: z.string().min(1).default("O cardápio ainda está sendo preparado."),
      searchAria: z.string().min(1).default("Buscar no cardápio"),
      /** Link "Montar uma encomenda" do contato. */
      builderLink: z.string().min(1).default("Montar uma encomenda"),
      builderAria: z.string().min(1).default("Montar encomenda"),
      /** Rótulos das linhas do contato e do campo de retirada/entrega do montador. */
      contactFromLabel: z.string().min(1).default("De"),
      contactHoursLabel: z.string().min(1).default("Horário de atendimento"),
      contactDeliveryLabel: z.string().min(1).default("Retirada / entrega / área"),
      contactOrderLabel: z.string().min(1).default("Pedido"),
      /** Em minúsculas, entra em "Faltam: ..." e "Escolha ..."; a legenda do campo a põe em maiúscula. */
      fulfillmentLabel: z.string().min(1).default("retirada ou entrega"),
      /** Texto curto sob o título de cada categoria no cardápio (ex.: entrega e pagamento). Nulo = sem texto. */
      categoryAside: optText,
      /** Quem confirma/informa na conversa ("a Lena confirma na conversa"). */
      ownerName: z.string().min(1).default("a Lena"),
      unknownItemText: z.string().min(1).default("Não encontramos esse sabor. Escolha abaixo."),
      incompleteLinkText: z.string().min(1).default("Link incompleto: falta indicar o sabor. Escolha abaixo."),
      /** Nota discreta nos itens sem foto real (ex.: "Ilustração; fotos reais em breve"). Nulo = sem nota. */
      illustrationNote: optText,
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
      layout: z.enum(["lista", "talao", "etiquetas", "bandeja", "prosa", "saquinhos"]).default("lista"),
      /** Ilustração de reserva dos itens sem foto. "neutra" = forma discreta do tema. */
      illustration: z.enum(["empada", "torta", "quiche", "neutra", "saquinho", "kit"]).default("empada"),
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
      /** Sabor em texto (opcional): ex. "Maracujá". Útil quando o nome do produto inclui o tipo. */
      flavor: optText,
      /** Nome usado na mensagem e nas listas do pedido para evitar ambiguidade (ex.: "Empada de Frango Cremoso"). Sem ele, usa `name`. */
      orderName: optText,
      /** Vaga de sabor ainda não confirmada: aparece discreta ("a confirmar") e não entra no pedido. Bloqueia publicação. */
      pendingFlavor: z.boolean().default(false),
      /** Versões comerciais. Vazio = uma variante implícita (priceCents/unitLabel). */
      variants: z.array(productVariantSchema).max(6).default([]),
      images: z.array(productImageSchema).max(8).default([]),
      publicSpec: publicSpecSchema.nullable().default(null),
    }),
  ),
  seo: z.object({
    title: z.string().min(1),
    description: z.string().min(1),
    /** SEO por página (opcional); sem ele, título e descrição saem do nome da marca. */
    pages: z
      .object({
        cardapio: pageSeo.nullable().default(null),
        encomendar: pageSeo.nullable().default(null),
        contato: pageSeo.nullable().default(null),
      })
      .prefault({}),
    /** Imagem de compartilhamento (Open Graph/Twitter): arquivo interno (/...). Sem ela, usa a logo, se houver. */
    shareImageUrl: safeHref.nullable().default(null),
    /** Texto alternativo da imagem de compartilhamento; padrão: nome de exibição. */
    shareImageAlt: optText,
    /** Origem https (com subcaminho opcional) do site. Sem query, hash, usuário/senha ou "//" no caminho; sai normalizada. */
    canonicalUrl: z
      .string()
      .superRefine((v, ctx) => {
        const r = parseCanonicalUrl(v);
        if (!r.ok) ctx.addIssue({ code: "custom", message: r.error });
      })
      .transform((v) => {
        const r = parseCanonicalUrl(v);
        return r.ok ? r.value : v;
      })
      .nullable(),
    /** Dimensões da imagem de compartilhamento (recomendado 1200x630); viram og:image:width/height. */
    shareImageWidth: z.number().int().positive().max(8000).nullable().default(null),
    shareImageHeight: z.number().int().positive().max(8000).nullable().default(null),
  }),
});

export type SiteConfig = z.output<typeof siteConfigSchema>;
export type SiteConfigInput = z.input<typeof siteConfigSchema>;
export type Product = SiteConfig["products"][number];
export type ProductVariant = z.output<typeof productVariantSchema>;
export type ProductImage = z.output<typeof productImageSchema>;
export type Category = SiteConfig["categories"][number];
