import Link from "next/link";
import type { SiteConfig } from "@/site-config/schema";
import { themeVars } from "@/site-config/theme";
import { NavMenu } from "../NavMenu";
import { IllustrationDefs } from "./illustration";
import { BoxSizes, ContactLabel, Hero, Menu, Order } from "./sections";
import "./caixa-carimbo.css";

/** Família visual "caixa-carimbo" (direção A). Toda marca, texto e cor vêm do SiteConfig. */
export function CaixaCarimboStorefront({ config }: { config: SiteConfig }) {
  const { identity, navigation } = config;
  return (
    <div className="site cc" style={themeVars(config)}>
      <IllustrationDefs />
      <a className="skip-link" href="#conteudo">
        Ir para o conteúdo
      </a>
      {config.isDemo && (
        <p className="demo-banner" role="note">
          <strong>Demonstração:</strong> conteúdo ilustrativo ainda não aprovado pelo cliente. Não é uma loja real.
        </p>
      )}
      <header className="header">
        <Link className="brand" href="/">
          {identity.displayName}
        </Link>
        <NavMenu items={navigation} />
      </header>
      <main id="conteudo" tabIndex={-1}>
        <Hero config={config} />
        <Menu config={config} />
        <BoxSizes config={config} />
        <Order config={config} />
        <ContactLabel config={config} />
      </main>
      <footer className="footer">
        <p>
          {identity.displayName}
          {config.isDemo ? " · Demonstração; dados comerciais pendentes." : ""}
        </p>
      </footer>
    </div>
  );
}
