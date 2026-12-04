import type { ReactNode } from "react";

interface RowProps {
  label: string;
  /** One sentence under the label. */
  description?: string;
  /** A current value shown left of the control, such as `Keycaps` or a path. */
  value?: ReactNode;
  /** Full-width content under the row: lists, forms, folder lists. */
  body?: ReactNode;
  /** The control: `OnOff`, a `.btn`, a select. */
  children?: ReactNode;
}

/** One setting: label and description on the left, value and control on the right. */
export function SettingRow({ label, description, value, body, children }: RowProps) {
  return (
    <div className="sr">
      <div className="sr-text">
        <div className="sr-label">{label}</div>
        {description && <p className="sr-desc">{description}</p>}
      </div>
      {(value || children) && (
        <div className="sr-ctl">
          {value}
          {children}
        </div>
      )}
      {body && <div className="sr-body">{body}</div>}
    </div>
  );
}
