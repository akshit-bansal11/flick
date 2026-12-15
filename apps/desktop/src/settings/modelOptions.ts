// Pure text for the Models page: price, capability tags and cheapest-first order.
import type { ModelRole, ModelView, ProviderModels } from "./types";

/** What a role needs from a model. */
export type Need = "text" | "image" | "video";

export const NEED: Record<ModelRole, Need> = {
  ask: "text",
  translate: "text",
  snip_text: "text",
  snip_image: "image",
  snip_video: "video",
};

const usd = (n: number): string => `$${Number(n.toFixed(3))}`;

/** Price per 1M tokens in words; "price unknown" when the API and catalog gave none. */
export function priceText(m: Pick<ModelView, "priceIn" | "priceOut">): string {
  if (m.priceIn === null && m.priceOut === null) return "price unknown";
  if ((m.priceIn ?? 0) + (m.priceOut ?? 0) === 0) return "free";
  return `${usd(m.priceIn ?? 0)} in, ${usd(m.priceOut ?? 0)} out per 1M tokens`;
}

/** Rank key: in plus out; unknown prices rank last. */
const rank = (m: ModelView): number =>
  m.priceIn === null && m.priceOut === null
    ? Number.POSITIVE_INFINITY
    : (m.priceIn ?? 0) + (m.priceOut ?? 0);

/** Cheapest first; equal ranks keep id order. */
export const cheapestFirst = (models: ModelView[]): ModelView[] =>
  [...models].sort((a, b) => {
    const ra = rank(a);
    const rb = rank(b);
    return ra === rb ? a.id.localeCompare(b.id) : ra < rb ? -1 : 1;
  });

/** Option text: id, price, then img, video and effort levels when present. */
export function optionText(m: ModelView): string {
  const tags = [priceText(m)];
  if (m.image) tags.push("img");
  if (m.video) tags.push("video");
  if (m.efforts.length > 0) tags.push(`effort ${m.efforts.join("/")}`);
  return `${m.id} (${tags.join(", ")})`;
}

/** True when the model is known and lacks what the role needs. */
export function lacks(need: Need, m: ModelView | undefined): boolean {
  if (!m) return false;
  return (need === "image" && !m.image) || (need === "video" && !m.video);
}

/** The model behind a `<provider>/<model>` id. */
export function find(providers: ProviderModels[], id: string): ModelView | undefined {
  for (const p of providers) {
    if (id.startsWith(`${p.id}/`)) {
      const m = p.models.find((x) => `${p.id}/${x.id}` === id);
      if (m) return m;
    }
  }
  return undefined;
}

/** Why Auto found nothing. */
export const NONE_REASON: Record<Need, string> = {
  text: "Add a provider in Providers first.",
  image: "No image-capable model among your providers.",
  video: "No video-capable model among your providers.",
};
