interface Props {
  checked: boolean;
  onChange: (next: boolean) => void;
  label: string;
  disabled?: boolean;
  describedBy?: string;
}

/** A native switch with its On or Off text. Tab focuses it; Space toggles it. */
export function OnOff({ checked, onChange, label, disabled, describedBy }: Props) {
  return (
    <label className="sw">
      <span className="sw-state">{checked ? "On" : "Off"}</span>
      <input
        type="checkbox"
        role="switch"
        aria-label={label}
        aria-checked={checked}
        aria-describedby={describedBy}
        checked={checked}
        disabled={disabled}
        onChange={(e) => onChange(e.target.checked)}
      />
    </label>
  );
}
