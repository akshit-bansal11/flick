import type { Metadata } from "next";
import Link from "next/link";
import { DOC_GROUPS, DOCS } from "@/lib/content";
import styles from "./prose.module.css";

export const metadata: Metadata = {
  title: "Docs",
  description: "Quick start, user guide, every feature, and the design decisions behind Flick.",
  alternates: { canonical: "/docs" },
};

export default function DocsIndex() {
  return (
    <div className={styles.prose}>
      <h1>Docs</h1>
      <p>
        New to Flick? Read the <Link href="/docs/quick-start">quick start</Link> first. It also
        covers what to do when something does not work.
      </p>
      {DOC_GROUPS.map((g) => (
        <section key={g}>
          <h2>{g}</h2>
          <ul>
            {DOCS.filter((d) => d.group === g).map((d) => (
              <li key={d.slug}>
                <Link href={`/docs/${d.slug}`}>{d.title}</Link>: {d.description}
              </li>
            ))}
          </ul>
        </section>
      ))}
    </div>
  );
}
