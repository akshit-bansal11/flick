import type { Metadata } from "next";
import Link from "next/link";
import { notFound } from "next/navigation";
import { siteUrl } from "@/brand";
import { DOCS, getDoc, readRepoFile } from "@/lib/content";
import { renderMarkdown } from "@/lib/markdown";
import styles from "../prose.module.css";

type Props = { params: Promise<{ slug: string }> };

export const generateStaticParams = () => DOCS.map(({ slug }) => ({ slug }));

export async function generateMetadata({ params }: Props): Promise<Metadata> {
  const { slug } = await params;
  const doc = getDoc(slug);
  if (!doc) return { title: "Not found" };
  return {
    title: doc.title,
    description: doc.description,
    alternates: { canonical: `/docs/${slug}` },
  };
}

export default async function DocPage({ params }: Props) {
  const { slug } = await params;
  const doc = getDoc(slug);
  const src = doc && readRepoFile(doc.file);
  if (!doc || !src) notFound();
  const crumbs = {
    "@context": "https://schema.org",
    "@type": "BreadcrumbList",
    itemListElement: [
      { "@type": "ListItem", position: 1, name: "Home", item: siteUrl },
      { "@type": "ListItem", position: 2, name: "Docs", item: `${siteUrl}/docs` },
      { "@type": "ListItem", position: 3, name: doc.title, item: `${siteUrl}/docs/${slug}` },
    ],
  };
  return (
    <div className={styles.prose}>
      <script
        type="application/ld+json"
        // The payload is built from the doc table; "<" is escaped so it cannot close the tag.
        // biome-ignore lint/security/noDangerouslySetInnerHtml: JSON-LD needs raw script text
        dangerouslySetInnerHTML={{ __html: JSON.stringify(crumbs).replace(/</g, "\\u003c") }}
      />
      <nav aria-label="Breadcrumb" className={styles.crumbs}>
        <ol>
          <li>
            <Link href="/">Home</Link>
          </li>
          <li>
            <Link href="/docs">Docs</Link>
          </li>
          <li aria-current="page">{doc.title}</li>
        </ol>
      </nav>
      {renderMarkdown(src, doc.file)}
    </div>
  );
}
