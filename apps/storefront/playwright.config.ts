import { defineConfig, devices } from "@playwright/test";

const isCI = !!process.env.CI;
// No CI os builds já foram feitos no passo anterior; localmente buildamos para nunca testar build velho.
const start = (port: number) => (isCI ? `npx next start -p ${port}` : `npm run build && npx next start -p ${port}`);

export default defineConfig({
  testDir: "./e2e",
  outputDir: "./e2e/results",
  forbidOnly: isCI,
  retries: isCI ? 1 : 0,
  reporter: [["list"]],
  use: { trace: "retain-on-failure", screenshot: "only-on-failure" },
  // O Playwright sobe os servidores em sequência: o build do segundo só começa depois do primeiro estar de pé.
  webServer: [
    {
      // Site demo das empadas (clients/empadas/site-config.example.json), preview.
      command: start(3101),
      url: "http://localhost:3101",
      env: { CATALOG_ENV: "preview" },
      reuseExistingServer: false,
      timeout: 180_000,
    },
    {
      // Fixture fictícia com produtos e WhatsApp, em outro diretório de build.
      command: start(3102),
      url: "http://localhost:3102",
      env: { CATALOG_ENV: "preview", SITE_CONFIG_PATH: "e2e/fixtures/loja-gama.json", NEXT_DIST_DIR: ".next-gama" },
      reuseExistingServer: false,
      timeout: 180_000,
    },
    {
      // Fixture fictícia SEM WhatsApp: cobre o estado desabilitado e o "Copiar mensagem" como botão primário.
      command: start(3103),
      url: "http://localhost:3103",
      env: { CATALOG_ENV: "preview", SITE_CONFIG_PATH: "e2e/fixtures/loja-sem-whatsapp.json", NEXT_DIST_DIR: ".next-sem-zap" },
      reuseExistingServer: false,
      timeout: 180_000,
    },
    {
      // Fixture fictícia com variantes, fotos (uma quebrada), caixa fechada e mínimo.
      command: start(3104),
      url: "http://localhost:3104",
      env: { CATALOG_ENV: "preview", SITE_CONFIG_PATH: "e2e/fixtures/loja-variantes.json", NEXT_DIST_DIR: ".next-variantes" },
      reuseExistingServer: false,
      timeout: 180_000,
    },
    {
      // Fixture no formato antigo (muitos sabores, sem variantes): busca, filtro e montador. Prova a retrocompatibilidade.
      command: start(3105),
      url: "http://localhost:3105",
      env: { CATALOG_ENV: "preview", SITE_CONFIG_PATH: "e2e/fixtures/loja-cardapio-busca.json", NEXT_DIST_DIR: ".next-busca" },
      reuseExistingServer: false,
      timeout: 180_000,
    },
    {
      // Fixture fictícia (snapshot do demo antes do cardápio de fim de ano): Doces sem preço, tortas em 3 apresentações.
      command: start(3106),
      url: "http://localhost:3106",
      env: { CATALOG_ENV: "preview", SITE_CONFIG_PATH: "e2e/fixtures/loja-doces.json", NEXT_DIST_DIR: ".next-doces" },
      reuseExistingServer: false,
      timeout: 180_000,
    },
    {
      // Segundo tenant (Nicoleli Glow, família glow): o próprio site-config.example.json do cliente, sem fork de código.
      command: start(3107),
      url: "http://localhost:3107",
      env: { CATALOG_ENV: "preview", SITE_CONFIG_PATH: "../../clients/nicoleli-glow/site-config.example.json", NEXT_DIST_DIR: ".next-nicoleli" },
      reuseExistingServer: false,
      timeout: 180_000,
    },
  ],
  projects: [
    { name: "desktop", use: { ...devices["Desktop Chrome"], viewport: { width: 1440, height: 900 } } },
    { name: "mobile", use: { ...devices["Pixel 7"], viewport: { width: 390, height: 844 } } },
  ],
});
