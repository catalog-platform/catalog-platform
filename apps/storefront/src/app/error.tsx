"use client";

import Link from "next/link";

/**
 * Erro de renderização: componente de cliente, sem acesso ao SiteConfig (que só é lido no servidor). Usa só os tokens
 * do tema que o layout já aplica no body (--c-*, fontes) para ficar na cara do site, com botões grandes.
 */
export default function Error({ reset }: { error: Error; reset: () => void }) {
  return (
    <main className="fallback themed-fallback" id="conteudo">
      {/* Defesa extra: a página de erro nunca deve ser indexada, mesmo que algo a sirva com status 200. */}
      <meta name="robots" content="noindex, nofollow" />
      <div className="state state-error" role="alert">
        <h1 className="state-title">Não conseguimos carregar esta página.</h1>
        <p>Pode ser uma falha temporária ou de conexão. Tente de novo; se continuar, volte mais tarde.</p>
        <div className="fallback-actions">
          <button type="button" className="fallback-btn fallback-btn-primary" onClick={reset}>
            Tentar novamente
          </button>
          <Link className="fallback-btn" href="/">
            Voltar ao início
          </Link>
        </div>
      </div>
    </main>
  );
}
