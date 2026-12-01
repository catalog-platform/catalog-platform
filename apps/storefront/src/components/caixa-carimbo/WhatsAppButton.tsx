import { whatsappLink } from "@/site-config/format";

interface Props {
  e164: string | null;
  message: string;
  label: string;
  /** Explica por que o botão está desligado (sem número aprovado). */
  disabledNote: string;
  /** Selo do botão ("ZAP"); nulo = sem selo. */
  tag?: string | null;
}

/**
 * Etiqueta de CTA. Com número: link real para o WhatsApp (apenas contato, não reserva estoque).
 * Sem número: estado desabilitado visível, focável e anunciado como indisponível, sem href.
 */
export function WhatsAppButton({ e164, message, label, disabledNote, tag = "ZAP" }: Props) {
  if (e164) {
    return (
      <a className="etiqueta-btn" href={whatsappLink(e164, message)}>
        {tag && <i aria-hidden="true">{tag}</i>}
        <span>{label}</span>
      </a>
    );
  }
  return (
    <button type="button" className="etiqueta-btn is-off" aria-disabled="true">
      {tag && <i aria-hidden="true">{tag}</i>}
      <span>
        {label}
        <small>{disabledNote}</small>
      </span>
    </button>
  );
}
