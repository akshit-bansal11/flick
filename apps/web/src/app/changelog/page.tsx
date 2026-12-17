import type { Metadata } from "next";
import { REPO_URL } from "@/brand";
import { readRepoFile } from "@/lib/content";
import { renderMarkdown } from "@/lib/markdown";
import styles from "../docs/prose.module.css";

export const metadata: Metadata = {
  title: "Changelog",
  description: "What changed in each Flick release.",
  alternates: { canonical: "/changelog" },
};

export default function Changelog() {
  const src = readRepoFile("CHANGELOG.md");
  if (!src) {
    return (
      <div className={styles.prose}>
        <h1>Changelog</h1>
        <p>
          No releases yet. See <a href={`${REPO_URL}/releases`}>GitHub releases</a>.
        </p>
      </div>
    );
  }
  return <div className={styles.prose}>{renderMarkdown(src, "CHANGELOG.md")}</div>;
}
