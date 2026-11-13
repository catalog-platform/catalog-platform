"use client";

import { useState } from "react";
import type { SiteConfig } from "@/site-config/schema";

/** Menu: lista inline no desktop; botão com disclosure acessível no mobile. */
export function NavMenu({ items }: { items: SiteConfig["navigation"] }) {
  const [open, setOpen] = useState(false);
  return (
    <nav aria-label="Principal" className="nav">
      <button
        type="button"
        className="nav-toggle"
        aria-expanded={open}
        aria-controls="nav-list"
        onClick={() => setOpen((v) => !v)}
      >
        {open ? "Fechar menu" : "Abrir menu"}
      </button>
      <ul id="nav-list" data-open={open}>
        {items.map((item) => (
          <li key={`${item.href}|${item.label}`}>
            <a href={item.href} onClick={() => setOpen(false)}>
              {item.label}
            </a>
          </li>
        ))}
      </ul>
    </nav>
  );
}
