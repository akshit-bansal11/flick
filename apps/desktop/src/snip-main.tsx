import { createRoot } from "react-dom/client";
import { APP_DISPLAY_NAME } from "./brand";
import { SnipApp } from "./snip/SnipApp";
import { applyTheme } from "./theme";
import "./tokens.css";
import "./snip/snip.css";
import "./snip/card.css";

document.title = APP_DISPLAY_NAME;
// Scheme from the OS until snip://start brings the saved theme; set before the first paint.
applyTheme(document.documentElement, null);

const container = document.getElementById("root");
if (container) {
  createRoot(container).render(<SnipApp />);
}
