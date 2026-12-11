import type { Metadata } from "next";
import Link from "next/link";
import { DOCS, type DocGroup } from "@/lib/content";
import styles from "./prose.module.css";

export const metadata: Metadata = {
  title: "Docs",
  description: "Guides, project policy and design decisions for Flick.",
  alternates: { canonical: "/docs" },
};

const groups: DocGroup[] = ["Guides", "Project", "Decisions"];

export default function DocsIndex() {
  return (
    <div className={styles.prose}>
      <h1>Docs</h1>
      {groups.map((g) => (
        <section key={g}>
          <h2>{g}</h2>
          <ul>
            {DOCS.filter((d) => d.group === g).map((d) => (
              <li key={d.slug}>
                <Link href={`/docs/${d.slug}`}>{d.title}</Link>
              </li>
            ))}
          </ul>
        </section>
      ))}
    </div>
  );
}
