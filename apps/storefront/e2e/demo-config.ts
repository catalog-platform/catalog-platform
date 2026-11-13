import { readFileSync } from "node:fs";
import path from "node:path";

/** Lê o config do demo das empadas: os testes comparam com ele em vez de repetir o número real no código. */
const demo = JSON.parse(readFileSync(path.resolve(__dirname, "../../../clients/empadas/site-config.example.json"), "utf8")) as {
  contact: { whatsappE164: string };
};

export const DEMO_E164 = demo.contact.whatsappE164;
/** "5511987654321" -> "(11) 98765-4321" (mesma regra do site, escrita à parte para o teste ser independente). */
export const DEMO_PHONE_LABEL = `(${DEMO_E164.slice(2, 4)}) ${DEMO_E164.slice(4, -4)}-${DEMO_E164.slice(-4)}`;
export const DEMO_WA_PREFIX = `https://wa.me/${DEMO_E164}?text=`;
