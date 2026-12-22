import { REPO_URL, VERSION } from "@/brand";

// Releases up to 1.0.1 were published under the older Windows file names.
const old = ["1.0.0", "1.0.1"].includes(VERSION);
const setup = old ? `Flick_${VERSION}_x64-setup.exe` : `Flick-${VERSION}-windows-setup.exe`;
const portable = old
  ? `Flick_${VERSION}_x64-portable.exe`
  : `Flick-${VERSION}-windows-portable.exe`;

export function Download() {
  return (
    <section id="download" aria-labelledby="download-title" className="section field">
      <div className="wrap split">
        <div>
          <h2 id="download-title">Download Flick for Windows</h2>
          <p className="lead">Windows 10 and 11, 64-bit. Free. No account.</p>
          <p className="actions">
            <a className="btn" href={`${REPO_URL}/releases/latest`}>
              Get the latest release
            </a>
          </p>
          <p className="note">
            Each release has an installer ({setup}) and a portable build ({portable}), with
            SHA256SUMS.txt, a signature for it (SHA256SUMS.txt.sig) and build provenance. The
            installer is not code-signed, so Windows SmartScreen may warn on first run: choose More
            info, then Run anyway, after you have checked the file below.
          </p>
          <p className="note">
            Each release also has a Mac build (macOS 13 or later) and Linux builds (x64 and arm64).
            They are new and untested on real machines: compiled and unit-tested in CI only. Install
            steps are in the <a href={`${REPO_URL}#mac-and-linux`}>README</a>.
          </p>
        </div>
        <div>
          <h3>Check your download</h3>
          <ol className="steps">
            <li>
              Hash the file in PowerShell:
              <code className="hash">Get-FileHash .\{setup} -Algorithm SHA256</code>
            </li>
            <li>
              Compare the hash with the line for that file in SHA256SUMS.txt. They must match.
            </li>
            <li>
              Verify where it was built, with the GitHub CLI:
              <code className="hash">
                gh attestation verify .\{setup} --repo akshit-bansal11/flick
              </code>
            </li>
            <li>
              Check the signature on SHA256SUMS.txt with{" "}
              <a href="https://jedisct1.github.io/minisign/">minisign</a>:
              <code className="hash">
                minisign -Vm SHA256SUMS.txt -x SHA256SUMS.txt.sig -P
                RWStrE3tdOTuqudh2GR9u/mCOtAxsCNSzWagvxZhE9835J8PSMKdsaNy
              </code>
            </li>
            <li>
              Or install with winget, once the package is accepted:
              <code className="hash">winget install AkshitBansal.Flick</code>
            </li>
          </ol>
        </div>
      </div>
    </section>
  );
}
