import Image from "next/image";
import Link from "next/link";
import type { SiteConfig } from "@/site-config/schema";
import { IS_STATIC_EXPORT, publicUrl } from "@/site-config/base-path";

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
  const remote = !logoUrl.startsWith("/");
  const unoptimized = remote || IS_STATIC_EXPORT;
  return (
    <Link className="brand brand-logo" href="/">
      <Image
        src={IS_STATIC_EXPORT ? publicUrl(logoUrl) : logoUrl}
        alt={name}
        width={size}
        height={size}
        priority
        unoptimized={unoptimized}
        className="brand-img"
      />
    </Link>
  );
}
