import { whatsappLink } from "@/site-config/format";

interface Props {
  e164: string | null;
  message: string;
  label: string;
  /** Explica por que o botão está desligado (sem número aprovado). */
  disabledNote: string;
}

/** Glifo do WhatsApp (balão com fone) desenhado em SVG, decorativo: o nome acessível é o texto do botão. */
function WhatsAppIcon() {
  return (
    <svg className="zap-icone" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
      <path
        d="M12 2.2a9.8 9.8 0 0 0-8.4 14.8L2.3 21.8l4.9-1.3A9.8 9.8 0 1 0 12 2.2z"
        fill="none"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinejoin="round"
      />
      <path
        transform="translate(6.3 6.3) scale(0.47)"
        d="M22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6 19.79 19.79 0 0 1-3.07-8.67A2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72 12.84 12.84 0 0 0 .7 2.81 2 2 0 0 1-.45 2.11L8.09 9.91a16 16 0 0 0 6 6l1.27-1.27a2 2 0 0 1 2.11-.45 12.84 12.84 0 0 0 2.81.7A2 2 0 0 1 22 16.92z"
        fill="currentColor"
      />
    </svg>
  );
}

/**
 * Etiqueta de CTA. Com número: link real para o WhatsApp (apenas contato, não reserva estoque).
 * Sem número: estado desabilitado visível, focável e anunciado como indisponível, sem href.
 */
export function WhatsAppButton({ e164, message, label, disabledNote }: Props) {
  if (e164) {
    return (
      <a className="etiqueta-btn" href={whatsappLink(e164, message)}>
        <i className="zap" aria-hidden="true">
          <WhatsAppIcon />
        </i>
        <span>{label}</span>
      </a>
    );
  }
  return (
    <button type="button" className="etiqueta-btn is-off" aria-disabled="true">
      <i className="zap" aria-hidden="true">
        <WhatsAppIcon />
      </i>
      <span>
        {label}
        <small>{disabledNote}</small>
      </span>
    </button>
  );
}
