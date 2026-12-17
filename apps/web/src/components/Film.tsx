import Image from "next/image";
import { APP_DISPLAY_NAME } from "@/brand";

const CAPTION = `From the demo film, which redraws ${APP_DISPLAY_NAME}'s interface with sample data.`;

/**
 * The two-minute demo. Captions are burned into the picture; the text track carries the same
 * narration for assistive technology. `preload="none"` keeps the 10 MB file off the wire until
 * someone presses play. A new cut gets a new file name, because /media is cached.
 */
export function DemoVideo() {
  return (
    <figure className="shot film">
      <video
        src="/media/flick-demo-1.mp4"
        poster="/media/flick-demo-1.jpg"
        width={1920}
        height={1080}
        controls
        playsInline
        preload="none"
        aria-label={`${APP_DISPLAY_NAME} demo, 2 minutes 12 seconds`}
      >
        <track
          kind="captions"
          src="/media/flick-demo-1.en.vtt"
          srcLang="en"
          label="English (same as the captions in the picture)"
        />
        <a href="/media/flick-demo-1.mp4">Download the demo video</a>
      </video>
      <figcaption>{CAPTION}</figcaption>
    </figure>
  );
}

/** A 16:9 still from the demo film. */
export function FilmStill({ src, alt }: { src: string; alt: string }) {
  return (
    <figure className="shot film">
      <Image
        src={src}
        alt={alt}
        width={1600}
        height={900}
        sizes="(min-width: 60rem) 45rem, 100vw"
      />
      <figcaption>{CAPTION}</figcaption>
    </figure>
  );
}
