import { ImageResponse } from "next/og";
import { APP_DISPLAY_NAME, SUBLINE, TAGLINE } from "@/brand";

export const alt = `${APP_DISPLAY_NAME}: ${TAGLINE}`;
export const size = { width: 1200, height: 630 };
export const contentType = "image/png";

// next/og cannot read CSS variables, so these are the Flick Dusk values of
// packages/tokens/palette.css (bg, text, muted, accent) as sRGB hex.
const BG = "#1b1917";
const TEXT = "#ebe7e1";
const MUTED = "#b4aea6";
const ACCENT = "#f0936a";

export default function Image() {
  return new ImageResponse(
    <div
      style={{
        width: "100%",
        height: "100%",
        display: "flex",
        flexDirection: "column",
        justifyContent: "flex-end",
        padding: 72,
        background: BG,
        color: TEXT,
      }}
    >
      <div style={{ fontSize: 40, color: ACCENT, fontWeight: 600 }}>{APP_DISPLAY_NAME}</div>
      <div style={{ fontSize: 112, fontWeight: 600, lineHeight: 1.05, marginTop: 16 }}>
        {TAGLINE}
      </div>
      <div style={{ fontSize: 34, color: MUTED, marginTop: 24 }}>{SUBLINE}</div>
    </div>,
    size,
  );
}
