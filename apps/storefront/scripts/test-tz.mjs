// Roda os testes unitários em fusos diferentes: datas do pedido não podem mudar de dia por causa do fuso.
import { spawnSync } from "node:child_process";
let failed = false;
for (const TZ of ["America/Sao_Paulo", "UTC", "Pacific/Auckland"]) {
  console.log("TZ=" + TZ);
  const r = spawnSync("npx", ["vitest", "run", "tests/order.test.ts"], { stdio: "inherit", shell: true, env: { ...process.env, TZ } });
  if (r.status !== 0) failed = true;
}
process.exit(failed ? 1 : 0);
