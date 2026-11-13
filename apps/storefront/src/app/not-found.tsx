import Link from "next/link";

export default function NotFound() {
  return (
    <main style={{ padding: "4rem 1rem", maxWidth: "40rem", margin: "0 auto", fontFamily: "system-ui, sans-serif" }}>
      <h1>Página não encontrada</h1>
      <p>O endereço pode ter mudado ou estar incorreto.</p>
      <p>
        <Link href="/">Voltar para o início</Link>
      </p>
    </main>
  );
}
