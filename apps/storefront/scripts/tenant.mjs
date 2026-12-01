// Roda o storefront para um tenant (config + distDir próprios), sem fork de código.
// Uso: node scripts/tenant.mjs nicoleli build|start|dev [porta]
//   build  -> next build (CATALOG_ENV=preview por padrão; defina CATALOG_ENV=production para provar o bloqueio de demo)
//   start  -> next start -p <porta> (padrão do tenant)
//   dev    -> next dev -p <porta>
//   static -> export estático em apps/storefront/<out> (NEXT_PUBLIC_BASE_PATH padrão do tenant; só gera, não publica)
import { spawnSync } from "node:child_process";
import { createRequire } from "node:module";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const TENANTS = {
  nicoleli: { config: "../../clients/nicoleli-glow/site-config.example.json", dist: ".next-nicoleli", port: 3106, out: "out-nicoleli", base: "/nicoleli-glow-previews", exclude: "brand" },
};
const [name, cmd = "build", portArg] = process.argv.slice(2);
const t = TENANTS[name];
if (!t || !["build", "start", "dev", "static"].includes(cmd)) {
  console.error(`Uso: node scripts/tenant.mjs <${Object.keys(TENANTS).join("|")}> <build|start|dev|static> [porta]`);
  process.exit(2);
}
const port = String(portArg ?? t.port);
const env = { ...process.env, CATALOG_ENV: process.env.CATALOG_ENV ?? "preview", SITE_CONFIG_PATH: t.config, NEXT_DIST_DIR: t.dist };
if (cmd === "static") {
  const r = spawnSync(process.execPath, [path.join(root, "scripts", "build-static.mjs")], {
    cwd: root,
    env: { ...env, NEXT_DIST_DIR: ".next-static-" + name, STATIC_OUT_DIR: t.out, STATIC_EXCLUDE: t.exclude, NEXT_PUBLIC_BASE_PATH: process.env.NEXT_PUBLIC_BASE_PATH ?? t.base },
    stdio: "inherit",
  });
  process.exit(r.status ?? 1);
}
const next = createRequire(path.join(root, "package.json")).resolve("next/dist/bin/next");
const args = cmd === "build" ? ["build"] : [cmd, "-p", port];
const r = spawnSync(process.execPath, [next, ...args], { cwd: root, env, stdio: "inherit" });
process.exit(r.status ?? 1);
