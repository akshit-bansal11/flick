import type { Metadata } from "next";
import Link from "next/link";

export const metadata: Metadata = { title: "Page not found" };

export default function NotFound() {
  return (
    <section className="wrap section">
      <h1>Page not found</h1>
      <p className="lead">There is no page at this address.</p>
      <p className="actions">
        <Link className="btn" href="/">
          Back to the home page
        </Link>
        <Link className="link" href="/docs">
          Read the docs
        </Link>
      </p>
    </section>
  );
}
