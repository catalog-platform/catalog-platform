import type { Page } from "@playwright/test";

/** Escolhe a data no calendário do montador: abre, avança de mês se preciso e toca no dia (que precisa estar habilitado). */
export async function pickDate(page: Page, iso: string) {
  const trigger = page.locator("#ob-date");
  if ((await trigger.getAttribute("aria-expanded")) !== "true") await trigger.click();
  const day = page.locator(`.ob-cal [data-day="${iso}"]`);
  for (let i = 0; i < 7 && (await day.count()) === 0; i++) await page.getByRole("button", { name: "Próximo mês" }).click();
  await day.click();
}

/** Primeiro dia habilitado do calendário (abre o calendário se estiver fechado): é a "data mínima" que a pessoa enxerga. */
export async function firstEnabledDay(page: Page) {
  const trigger = page.locator("#ob-date");
  if ((await trigger.getAttribute("aria-expanded")) !== "true") await trigger.click();
  return page.locator(".ob-cal button[data-day]:not(:disabled)").first().getAttribute("data-day");
}

/** Fecha o calendário com Esc (o foco volta ao botão da data). */
export async function closeCalendar(page: Page) {
  await page.keyboard.press("Escape");
  await page.locator(".ob-cal").waitFor({ state: "detached" });
}
