import { readFileSync } from "node:fs";
import path from "node:path";
import { expect, test, type Page } from "@playwright/test";

// Regra do site: nenhuma palavra é partida no meio (botões, fichas, rótulos, cabeçalhos). O detector é o mesmo do
// scripts/mobile-audit.mjs (scripts/broken-words.mjs). Demo das empadas (:3101), 320 e 360 px, fonte 130% e 160%.
test.use({ baseURL: "http://localhost:3105", timezoneId: "America/Sao_Paulo", locale: "pt-BR" });

const DETECTOR = readFileSync(path.resolve(__dirname, "../../../scripts/broken-words.mjs"), "utf8").replace(
  "export const findBrokenWords =",
  "window.findBrokenWords =",
);
const NOW = new Date("2026-11-13T10:10:00-03:00");
/** Rotas verificadas em dois sites: o demo novo da Lena (:3101) e a fixture no formato antigo, com muitos sabores (:3105). */
const SERVERS = [
  { label: "demo", base: "http://localhost:3101", routes: ["/", "/cardapio", "/cardapio?q=frango", "/cardapio?cat=tortas-doces", "/cardapio?cat=empadas", "/cardapio?cat=quiches", "/cardapio?cat=salgados", "/cardapio?q=pizza", "/encomendar", "/contato", "/nao-existe"] },
  { label: "busca", base: "http://localhost:3105", routes: ["/", "/cardapio", "/cardapio?q=fran", "/cardapio?cat=mini", "/cardapio?q=pizza", "/encomendar", "/contato", "/nao-existe"] },
];

async function broken(page: Page): Promise<string[]> {
  await page.addScriptTag({ content: DETECTOR });
  const list = await page.evaluate(() => (window as unknown as { findBrokenWords: () => { word: string; el: string; context: string }[] }).findBrokenWords());
  return list.map((b) => `"${b.word}" em ${b.el} ("${b.context}")`);
}

for (const width of [320, 360]) {
  for (const pct of [130, 160]) {
    test.describe(`${width}px com fonte ${pct}%`, () => {
      test.beforeEach(async ({ page }) => {
        await page.setViewportSize({ width, height: 740 });
        await page.clock.setFixedTime(NOW);
      });
      for (const { label, base, routes } of SERVERS) {
      for (const route of routes) {
        test(`${label} ${route}: nenhuma palavra partida`, async ({ page }) => {
          await page.goto(base + route);
          await page.waitForLoadState("networkidle");
          await page.addStyleTag({ content: `html { font-size: ${pct}% !important; }` });
          expect(await broken(page)).toEqual([]);
        });
      }
      }
      test("/encomendar com entrega, erros, avisos e confirmação: nenhuma palavra partida", async ({ page }) => {
        await page.goto("/encomendar?sabor=nao-existe");
        await page.locator(".ob[data-ready=true]").waitFor();
        await page.addStyleTag({ content: `html { font-size: ${pct}% !important; }` });
        await page.getByRole("radio", { name: /Entrega/ }).check();
        await page.getByRole("textbox", { name: "Quantidade de Frango", exact: true }).fill("1200");
        await page.locator("#ob-notes").fill("n ".repeat(200));
        await page.getByRole("button", { name: "Copiar mensagem" }).click();
        expect(await broken(page)).toEqual([]);
        await page.getByRole("button", { name: "Limpar pedido" }).click();
        expect(await broken(page)).toEqual([]);
      });
    });
  }
}

test("o detector enxerga uma palavra partida (teste do próprio teste)", async ({ page }) => {
  await page.setContent('<p id="p" style="width:60px;font:20px sans-serif;overflow-wrap:anywhere">Tradicionais</p>');
  expect((await broken(page)).length).toBe(1);
  await page.setContent('<p style="width:200px;font:20px sans-serif">Duas palavras curtas</p>');
  expect(await broken(page)).toEqual([]);
});
