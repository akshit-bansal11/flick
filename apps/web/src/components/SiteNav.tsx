import Image from "next/image";
import Link from "next/link";
import { APP_DISPLAY_NAME, REPO_URL } from "@/brand";

export function SiteNav() {
  return (
    <header className="wrap">
      <nav aria-label="Main" className="nav">
        <Link href="/" className="brand">
          <Image src="/logo-mark.svg" alt="" width={28} height={28} unoptimized />
          {APP_DISPLAY_NAME}
        </Link>
        <Link href="/#demo">Demo</Link>
        <Link href="/#snip">Snip</Link>
        <Link href="/#download">Download</Link>
        <Link href="/docs">Docs</Link>
        <Link href="/changelog">Changelog</Link>
        <a href={REPO_URL}>GitHub</a>
      </nav>
    </header>
  );
}
