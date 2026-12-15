import { SHOT_CAPTION, SHOTS, type ShotName } from "@/lib/shots";

type Props = { name: ShotName; light?: ShotName; priority?: boolean };

const src = (n: ShotName) => `/shots/${n}.png`;

/** A captioned CI screenshot (1600x1000). Plain img: the file may not exist yet. */
export function Shot({ name, light, priority }: Props) {
  return (
    <figure className="shot">
      <picture>
        {light && <source media="(prefers-color-scheme: light)" srcSet={src(light)} />}
        <img
          src={src(name)}
          alt={SHOTS[name]}
          width={1600}
          height={1000}
          loading={priority ? "eager" : "lazy"}
          decoding="async"
          fetchPriority={priority ? "high" : undefined}
        />
      </picture>
      <figcaption>{SHOT_CAPTION}</figcaption>
    </figure>
  );
}
