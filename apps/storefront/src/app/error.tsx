"use client";

import { ErrorState } from "@/components/feedback";

export default function Error({ reset }: { error: Error; reset: () => void }) {
  return (
    <main className="fallback">
      <ErrorState
        title="Não conseguimos carregar esta página."
        action={
          <button type="button" className="fallback-btn" onClick={reset}>
            Tentar novamente
          </button>
        }
      >
        Pode ser uma falha temporária ou de conexão. Tente de novo; se continuar, volte mais tarde.
      </ErrorState>
    </main>
  );
}
