import Image from "next/image";
import Link from "next/link";
import type { SiteConfig } from "@/site-config/schema";

/** Marca no cabeçalho: logo (theme.logoUrl) com alt = nome, ou o nome em texto. Sempre leva a "/". */
export function BrandLink({ config, size = 64 }: { config: SiteConfig; size?: number }) {
  const { logoUrl } = config.theme;
  const name = config.identity.displayName;
  if (!logoUrl) {
    return (
      <Link className="brand" href="/">
        {name}
      </Link>
    );
  }
  return (
    <Link className="brand brand-logo" href="/">
      <Image
        src={logoUrl}
        alt={name}
        width={size}
        height={size}
        priority
        unoptimized={!logoUrl.startsWith("/")}
        className="brand-img"
      />
    </Link>
  );
}
