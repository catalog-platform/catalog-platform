import Link from "next/link";
import { EmptyState } from "@/components/feedback";

export default function NotFound() {
  return (
    <main className="fallback">
      <h1>Página não encontrada</h1>
      <EmptyState title="O endereço pode ter mudado ou estar incorreto.">
        Volte para o início e procure pelo que precisa.
      </EmptyState>
      <p>
        <Link href="/">Voltar para o início</Link>
      </p>
    </main>
  );
}
