// Builds the UI module with esbuild.
//   node build.mjs             dist/CS2Od.mjs   the game module (ES module, default export = register(moduleRegistry), banner with the module Id)
//   node build.mjs --preview   preview/preview.js   the browser preview bundle (React comes from preview/index.html)
// esbuild instead of the official webpack template: the installed mods ship plain ES modules that read window.React and window["cs2/..."], which is all this module
// needs, and it builds offline from one small dependency. See docs/OD_UI.md.
import { build } from "esbuild";
import { mkdirSync, copyFileSync, readdirSync, existsSync, rmSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const preview = process.argv.includes("--preview");
const version = "1.0.0";

const banner = `/*!
 * Cities: Skylines II UI Module
 *
 * Id: CS2Od
 * Author: Abhas Dudeja
 * Version: ${version}
 * Dependencies:
 */`;

const common = {
  bundle: true,
  target: "es2020",
  jsx: "transform",
  jsxFactory: "h",
  jsxFragment: "Fragment",
  loader: { ".js": "jsx" },
  logLevel: "info",
  legalComments: "none",
  sourcemap: false,
  minify: false,
  charset: "utf8",
};

if (preview) {
  await build({
    ...common,
    entryPoints: [join(here, "src/preview.js")],
    outfile: join(here, "preview/preview.js"),
    format: "iife",
    define: { "process.env.NODE_ENV": '"development"' },
  });
  // ODFLOW: the road-flow section's own preview page (preview/flow.html) on a fake game host
  await build({
    ...common,
    entryPoints: [join(here, "src/previewFlow.js")],
    outfile: join(here, "preview/flow_preview.js"),
    format: "iife",
    define: { "process.env.NODE_ENV": '"development"' },
  });
} else {
  const dist = join(here, "dist");
  rmSync(dist, { recursive: true, force: true });
  mkdirSync(dist, { recursive: true });
  await build({
    ...common,
    entryPoints: [join(here, "src/index.js")],
    outfile: join(dist, "CS2Od.mjs"),
    format: "esm",
    banner: { js: banner },
  });
  // optional static assets next to the module (images/ is served as coui://ui-mods/images/...)
  const img = join(here, "images");
  if (existsSync(img)) {
    mkdirSync(join(dist, "images"), { recursive: true });
    for (const f of readdirSync(img)) copyFileSync(join(img, f), join(dist, "images", f));
  }
}
