import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import { validateSiteConfig } from "@/site-config/validate";
import { contrastRatio, DEFAULT_FILLINGS, DEFAULT_PAPER, MIN_TEXT_CONTRAST, pickTextColor, textOptions, themeVars } from "@/site-config/theme";

/** Paleta creme, marrom e verde-oliva (F1-10, aprovada em 20/11/2026): valores e pares de texto do demo da Lena. */
const file = path.resolve(import.meta.dirname, "../../../clients/empadas/site-config.example.json");
const parsed = validateSiteConfig(JSON.parse(readFileSync(file, "utf8")));
if (!parsed.ok) throw new Error(parsed.errors.join("\n"));
const { colors } = parsed.config.theme;

describe("paleta do demo da Lena", () => {
  it("usa os tokens aprovados", () => {
    expect(colors).toMatchObject({
      background: "#F4EBD9",
      paper: "#FBF6EA",
      sand: "#E6D5B4",
      text: "#2E1B0E",
      primary: "#2E1B0E",
      surfaceDark: "#3A2413",
      accent: "#652D08",
      secondary: "#4F5D2F",
      highlight: "#D9A441",
    });
    expect(parsed.config.theme.fontHeading).toBe("Big Shoulders Display");
    expect(parsed.config.theme.fontBody).toBe("Bitter");
  });

  it("todo par texto/fundo usado pelo tema tem contraste AA (>= 4,5)", () => {
    const pairs: [string, string, string][] = [
      ["texto sobre página", colors.text, colors.background],
      ["texto sobre cartão", colors.primary, colors.paper!],
      ["texto sobre areia", colors.primary, colors.sand!],
      ["ênfase sobre página", colors.accent!, colors.background],
      ["ênfase sobre cartão", colors.accent!, colors.paper!],
      ["ênfase sobre areia", colors.accent!, colors.sand!],
      ["botão oliva", colors.paper!, colors.secondary],
      ["cabeçalho/rodapé/blocos escuros", colors.paper!, colors.surfaceDark!],
      ["destaque mel sobre marrom escuro", colors.highlight!, colors.surfaceDark!],
      ["texto sobre mel", colors.primary, colors.highlight!],
      ["oliva sobre página (links, bordas)", colors.secondary, colors.background],
    ];
    for (const [label, fg, bg] of pairs) expect(contrastRatio(fg, bg), label).toBeGreaterThanOrEqual(MIN_TEXT_CONTRAST);
  });

  it("recheios do demo e padrões do tema passam com a tinta ou com o papel", () => {
    for (const f of [...colors.fillings, ...DEFAULT_FILLINGS]) {
      const best = Math.max(contrastRatio(f, colors.primary), contrastRatio(f, colors.paper ?? DEFAULT_PAPER));
      expect(best, f).toBeGreaterThanOrEqual(MIN_TEXT_CONTRAST);
    }
    for (const p of parsed.config.products) {
      if (!p.fillingColor) continue;
      const best = Math.max(contrastRatio(p.fillingColor, colors.primary), contrastRatio(p.fillingColor, colors.paper!));
      expect(best, p.slug).toBeGreaterThanOrEqual(MIN_TEXT_CONTRAST);
    }
  });

  it("cartões de torta renderizados: o texto escolhido (nome, preço, PEDIR) passa de 5,5:1 sobre a cor do sabor", () => {
    const opts = textOptions(parsed.config);
    const tortas = parsed.config.products.filter((p) => p.categoryKeys.includes("tortas-doces") && p.status === "PUBLISHED");
    expect(tortas.length).toBe(4);
    for (const p of tortas) {
      const { color, ratio } = pickTextColor(p.fillingColor!, opts);
      expect(color, p.slug).toBe(colors.primary); // tinta, como no cartão
      expect(ratio, p.slug).toBeGreaterThanOrEqual(5.5);
    }
  });

  it("nenhuma cor do demo é vermelho vivo", () => {
    const all = [...Object.values(colors).flat().filter((v): v is string => typeof v === "string"), ...parsed.config.products.map((p) => p.fillingColor ?? "#000000")];
    for (const hex of all) {
      const [r, g, b] = [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16)) as [number, number, number];
      expect(r > 170 && g < 100 && b < 100, hex).toBe(false);
    }
  });

  it("sand é opcional e vira variável CSS só quando existe", () => {
    expect(themeVars(parsed.config)["--c-sand" as never]).toBe("#E6D5B4");
    const semSand = structuredClone(parsed.config);
    semSand.theme.colors.sand = null;
    expect("--c-sand" in themeVars(semSand)).toBe(false);
  });
});
