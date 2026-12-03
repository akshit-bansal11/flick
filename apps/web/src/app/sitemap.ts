import type { MetadataRoute } from "next";
import { siteUrl } from "@/brand";
import { DOCS, readRepoFile } from "@/lib/content";

/** Paths of every page that renders: home, docs index, changelog and each doc whose file exists. */
const paths = (): string[] => [
  "/",
  "/docs",
  "/changelog",
  ...DOCS.filter((d) => readRepoFile(d.file) !== null).map((d) => `/docs/${d.slug}`),
];

export default function sitemap(): MetadataRoute.Sitemap {
  return paths().map((p) => ({ url: `${siteUrl}${p === "/" ? "" : p}` }));
}
