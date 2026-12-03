import { APP_DISPLAY_NAME, REPO_URL } from "@/brand";

export function SiteFooter() {
  return (
    <footer className="wrap foot">
      <span className="name">{APP_DISPLAY_NAME}</span>
      <p>
        Free and open source under the MIT licence. <a href={REPO_URL}>Source on GitHub</a>.
      </p>
    </footer>
  );
}
