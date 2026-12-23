import { expect, test } from "bun:test";
import { existsSync, readdirSync, readFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";

const root = resolve(import.meta.dir, "../..");
const read = (path: string) =>
  readFileSync(path, "utf8").replaceAll("\r\n", "\n");
const files = [
  ...readdirSync(root).filter((name) => name.endsWith(".md")),
  ...readdirSync(join(root, "docs"))
    .filter((name) => name.endsWith(".md"))
    .map((name) => `docs/${name}`),
].map((name) => join(root, name));

const withoutCode = (text: string) => text.replace(/^```[\s\S]*?^```/gm, "");

// The same rules GitHub uses for heading links.
const anchors = (path: string) => {
  const seen = new Map<string, number>();
  return new Set(
    [...withoutCode(read(path)).matchAll(/^#{1,6} (.+)$/gm)].map(([, title]) => {
      const slug = title
        .trim()
        .toLowerCase()
        .replace(/\[([^\]]*)\]\([^)]*\)/g, "$1")
        .replace(/[^\p{L}\p{N}_\- ]/gu, "")
        .replaceAll(" ", "-");
      const count = seen.get(slug) ?? 0;
      seen.set(slug, count + 1);
      return count === 0 ? slug : `${slug}-${count}`;
    }),
  );
};

test("links between documents lead to an existing file and heading", () => {
  const repository = "https://github.com/Tien-Lam/LaunchDeck/blob/main/";
  const broken: string[] = [];
  let checked = 0;

  for (const file of files) {
    for (const [, link] of withoutCode(read(file)).matchAll(
      /\]\(([^)\s]+)\)/g,
    )) {
      const inRepository = link.startsWith(repository);
      if (/^[a-z]+:/.test(link) && !inRepository) continue;
      const [path, anchor] = (
        inRepository ? link.slice(repository.length) : link
      ).split("#");
      const target = path
        ? join(inRepository ? root : dirname(file), path)
        : file;
      checked++;
      if (
        !existsSync(target) ||
        (anchor && target.endsWith(".md") && !anchors(target).has(anchor))
      )
        broken.push(`${file.slice(root.length + 1)}: ${link}`);
    }
  }

  expect(broken).toEqual([]);
  expect(checked).toBeGreaterThan(20);
});

test("the full example in CONFIG.md is the sample config", () => {
  const sample = JSON.parse(read(join(root, "config.sample.json")));
  const examples = [
    ...read(join(root, "docs/CONFIG.md")).matchAll(/^```json\n([\s\S]*?)^```/gm),
  ].map(([, json]) => {
    try {
      return JSON.parse(json);
    } catch {
      return undefined; // Shortened examples are not valid JSON.
    }
  });

  expect(examples).toContainEqual(sample);
});

test("the release notes are for the package version", () => {
  const version = read(
    join(root, "LaunchDeck.Package/Package.appxmanifest"),
  ).match(/<Identity [^>]*Version="(\d+\.\d+\.\d+)\.0"/)?.[1];

  expect(version).toBeDefined();
  // A prerelease or build suffix is not part of the package version.
  expect(
    read(join(root, "RELEASE_NOTES.md")).split("\n")[0].split(/[-+]/)[0],
  ).toBe(`# LaunchDeck ${version}`);
});
