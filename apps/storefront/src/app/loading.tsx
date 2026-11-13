import { Skeleton } from "@/components/feedback";

export default function Loading() {
  return (
    <main className="fallback" aria-busy="true">
      <p className="visually-hidden">Carregando…</p>
      <Skeleton lines={4} />
    </main>
  );
}
