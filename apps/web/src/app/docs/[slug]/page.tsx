import type { Metadata } from "next";
import { notFound } from "next/navigation";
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
    description: `${doc.title}: ${doc.group.toLowerCase()} documentation for Flick.`,
    alternates: { canonical: `/docs/${slug}` },
  };
}

export default async function DocPage({ params }: Props) {
  const doc = getDoc((await params).slug);
  const src = doc && readRepoFile(doc.file);
  if (!src) notFound();
  return <div className={styles.prose}>{renderMarkdown(src)}</div>;
}
