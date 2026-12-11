import { type ReactNode, useId } from "react";
import { Icon, type IconName } from "./icons";

interface PageHeaderProps {
  icon: IconName;
  title: string;
  /** One line under the title. */
  children?: ReactNode;
}

/** The top of a settings page: icon tile, the page's one `h1`, and a one-line description. */
export function PageHeader({ icon, title, children }: PageHeaderProps) {
  return (
    <header className="s-head">
      <span className="s-tile">
        <Icon name={icon} />
      </span>
      <div className="s-head-text">
        <h1 className="s-h1">{title}</h1>
        {children && <p className="s-lede">{children}</p>}
      </div>
    </header>
  );
}

interface SectionProps {
  title: string;
  description?: string;
  /** Rows go in the card. */
  children: ReactNode;
}

/** A titled group of rows in one card. */
export function Section({ title, description, children }: SectionProps) {
  const id = useId();
  return (
    <section className="s-sec" aria-labelledby={id}>
      <h2 id={id} className="s-h2">
        {title}
      </h2>
      {description && <p className="s-cap">{description}</p>}
      <div className="s-card">{children}</div>
    </section>
  );
}
