import path from "node:path";
import { lexer, type Token, type Tokens, walkTokens } from "marked";
import { createElement as h, type ReactNode } from "react";
import { REPO_URL } from "@/brand";
import { DOCS } from "./content";

const slugByFile = new Map(DOCS.map((d) => [d.file, d.slug]));

/**
 * Maps a link written in the repo file `from` to its site address: published docs and the
 * changelog stay on the site, doc folders go to /docs, anything else to the file on GitHub.
 * Absolute and hash-only links pass through; script-like schemes are blanked.
 */
export function resolveHref(href: string, from: string): string {
  if (/^\s*(javascript|data|vbscript):/i.test(href)) return "#";
  if (/^([a-z][a-z0-9+.-]*:|[#/?])/i.test(href)) return href;
  const [, target = "", rest = ""] = /^([^#?]*)(.*)$/.exec(href) ?? [];
  const file = path.posix.join(path.posix.dirname(from), target);
  const slug = slugByFile.get(file);
  if (slug) return `/docs/${slug}${rest}`;
  if (file === "CHANGELOG.md") return `/changelog${rest}`;
  if (/^docs(\/(adr|features))?\/?$/.test(file)) return `/docs${rest}`;
  return `${REPO_URL}/blob/main/${file}${rest}`;
}

type HeadingWithId = Tokens.Heading & { id?: string };

/** The anchor GitHub gives a heading, so a #link written for GitHub also works on the site. */
const anchor = (text: string) =>
  text
    .toLowerCase()
    .replace(/[^\p{L}\p{N} _-]/gu, "")
    .replaceAll(" ", "-");

function inline(tokens: Token[] | undefined): ReactNode[] {
  return (tokens ?? []).map((t, i) => node(t, i));
}

function node(t: Token, key: number): ReactNode {
  switch (t.type) {
    case "heading": {
      const x = t as Tokens.Heading;
      return h(
        `h${Math.min(Math.max(x.depth, 1), 6)}`,
        { key, id: (x as HeadingWithId).id },
        inline(x.tokens),
      );
    }
    case "paragraph":
      return h("p", { key }, inline((t as Tokens.Paragraph).tokens));
    case "text": {
      const x = t as Tokens.Text;
      return x.tokens ? h("span", { key }, inline(x.tokens)) : x.text;
    }
    case "escape":
      return (t as Tokens.Escape).text;
    case "strong":
      return h("strong", { key }, inline((t as Tokens.Strong).tokens));
    case "em":
      return h("em", { key }, inline((t as Tokens.Em).tokens));
    case "del":
      return h("del", { key }, inline((t as Tokens.Del).tokens));
    case "codespan":
      return h("code", { key }, (t as Tokens.Codespan).text);
    case "code": {
      const x = t as Tokens.Code;
      return h(
        "pre",
        { key, tabIndex: 0, role: "region", "aria-label": "Code" },
        h("code", { className: x.lang ? `language-${x.lang}` : undefined }, x.text),
      );
    }
    case "list": {
      const x = t as Tokens.List;
      const items = x.items.map((it, i) => h("li", { key: i }, inline(it.tokens)));
      return x.ordered
        ? h("ol", { key, start: x.start === "" ? undefined : x.start }, items)
        : h("ul", { key }, items);
    }
    case "table": {
      const x = t as Tokens.Table;
      const cell = (tag: "th" | "td") => (c: Tokens.TableCell, i: number) =>
        h(tag, { key: i, style: c.align ? { textAlign: c.align } : undefined }, inline(c.tokens));
      return h(
        "table",
        { key, tabIndex: 0, "aria-label": "Table" },
        h("thead", null, h("tr", null, x.header.map(cell("th")))),
        h(
          "tbody",
          null,
          x.rows.map((r, i) => h("tr", { key: i }, r.map(cell("td")))),
        ),
      );
    }
    case "blockquote":
      return h("blockquote", { key }, inline((t as Tokens.Blockquote).tokens));
    case "hr":
      return h("hr", { key });
    case "br":
      return h("br", { key });
    case "link": {
      const x = t as Tokens.Link;
      return h("a", { key, href: x.href, title: x.title ?? undefined }, inline(x.tokens));
    }
    case "image":
      return (t as Tokens.Image).text;
    default:
      return null;
  }
}

/** Renders trusted repo Markdown from the file `from`; raw HTML is dropped. */
export function renderMarkdown(src: string, from: string): ReactNode[] {
  const tokens = lexer(src);
  const seen = new Map<string, number>();
  walkTokens(tokens, (t) => {
    if (t.type === "link") (t as Tokens.Link).href = resolveHref((t as Tokens.Link).href, from);
    if (t.type === "heading") {
      const id = anchor((t as Tokens.Heading).text);
      const repeats = seen.get(id) ?? 0;
      seen.set(id, repeats + 1);
      (t as HeadingWithId).id = repeats ? `${id}-${repeats}` : id;
    }
  });
  return inline(tokens);
}
