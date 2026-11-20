import { expect, test, type Page } from "@playwright/test";

// Demo das empadas (:3101), build servido pelo `next start`: mede o estilo COMPUTADO do foco, não o CSS-fonte
// (a ordem das folhas no build já fez `.cc :focus-visible` vencer o anel de papel por empate de especificidade).
test.use({ baseURL: "http://localhost:3101", timezoneId: "America/Sao_Paulo", locale: "pt-BR" });

const rgb = (c: string) => (c.match(/\d+(\.\d+)?/g) ?? []).slice(0, 3).map(Number) as [number, number, number];
const lum = ([r, g, b]: [number, number, number]) => {
  const f = (v: number) => ((v /= 255) <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4);
  return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b);
};
const contrast = (a: string, b: string) => {
  const [x, y] = [lum(rgb(a)), lum(rgb(b))].sort((p, q) => q - p) as [number, number];
  return (x + 0.05) / (y + 0.05);
};

async function focusStyle(page: Page, selector: string) {
  const el = page.locator(selector).first();
  await el.scrollIntoViewIfNeeded();
  await page.keyboard.press("Tab"); // modalidade de teclado: `:focus-visible` vale no foco programático seguinte
  await el.focus();
  return el.evaluate((e) => {
    const s = getComputedStyle(e);
    const dark = getComputedStyle(document.querySelector(".ob-sum")!).backgroundColor; // o escuro do bloco e o da barra são o mesmo token
    return { outlineColor: s.outlineColor, outlineWidth: s.outlineWidth, outlineStyle: s.outlineStyle, boxShadow: s.boxShadow, bg: s.backgroundColor, dark };
  });
}

test("foco dos botões do resumo e da barra escuros: anel de papel computado, com 3:1 contra o escuro e o mel", async ({ page, isMobile }) => {
  await page.goto("/encomendar");
  await page.locator(".ob[data-ready=true]").waitFor();
  await page.getByRole("button", { name: /^Aumentar/ }).first().click();
  // a barra só aparece com o resumo fora da tela: ela vem primeiro
  const targets = [".ob-sum .ob-btn.ob-primary", ".ob-sum .ob-btn:not(.ob-primary)"];
  if (isMobile) {
    await expect(page.locator(".ob-bar a.ob-btn")).toBeVisible();
    targets.unshift(".ob-bar a.ob-btn");
  }
  for (const sel of targets) {
    const st = await focusStyle(page, sel);
    const paper = await page.locator(".ob-preview").evaluate((e) => getComputedStyle(e).backgroundColor);
    expect(st.outlineStyle, sel).toBe("solid");
    expect(st.outlineWidth, sel).toBe("3px");
    expect(st.outlineColor, sel).toBe(paper); // papel, não a tinta
    // sombra de 6 px na cor do bloco escuro: separa o anel do botão mel
    expect(st.boxShadow, sel).toContain(st.dark);
    expect(st.boxShadow, sel).toContain("6px");
    expect(contrast(st.outlineColor, st.dark), `${sel} anel x escuro`).toBeGreaterThanOrEqual(3);
    if (st.bg !== "rgba(0, 0, 0, 0)") expect(contrast(st.dark, st.bg), `${sel} vão escuro x botão`).toBeGreaterThanOrEqual(3);
  }
});

test("foco no cabeçalho escuro e no menu: anel mel visível (3:1 contra o cabeçalho)", async ({ page }) => {
  await page.goto("/contato");
  await page.keyboard.press("Tab"); // skip-link
  await page.keyboard.press("Tab"); // marca ou menu
  const st = await page.evaluate(() => {
    const e = document.activeElement as HTMLElement;
    const s = getComputedStyle(e);
    return { outlineColor: s.outlineColor, header: getComputedStyle(document.querySelector(".header")!).backgroundColor, width: s.outlineWidth };
  });
  expect(st.width).toBe("3px");
  expect(contrast(st.outlineColor, st.header)).toBeGreaterThanOrEqual(3);
});
