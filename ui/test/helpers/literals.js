// Test helper: finds the string literals of a source file that end up on screen unlocalised. The file is compiled by esbuild (JSX -> h(...) calls, one normal form), then a small
// tokenizer walks the output: the children of every h(...) call that are ONE string literal are JSX text (or {"literal"} containers); object properties like label: "..." are prop
// strings; every other string token is reported in `all` (the broader check looks for English phrases in them).
import { transform } from "esbuild";
import { readFileSync } from "node:fs";

const PROP_NAMES = new Set(["label", "title", "placeholder", "anyLabel", "tooltip", "alt", "header", "detail", "message", "note", "text", "subtitle", "summaryNoun"]);

function tokenize(src) {
  const toks = [];
  let i = 0;
  const n = src.length;
  const push = (type, value, start) => toks.push({ type, value, start, end: i });
  const regexAllowed = () => {
    const p = toks[toks.length - 1];
    if (!p) return true;
    if (p.type === "num" || p.type === "str" || p.type === "tpl" || p.type === "regex") return false;
    if (p.type === "id") return ["return", "typeof", "in", "of", "new", "delete", "void", "throw", "case", "else", "do"].includes(p.value);
    return ![")", "]", "}"].includes(p.value);
  };
  while (i < n) {
    const c = src[i];
    if (/\s/.test(c)) { i++; continue; }
    if (c === "/" && src[i + 1] === "/") { while (i < n && src[i] !== "\n") i++; continue; }
    if (c === "/" && src[i + 1] === "*") { i = src.indexOf("*/", i + 2); i = i < 0 ? n : i + 2; continue; }
    const start = i;
    if (c === '"' || c === "'") {
      i++;
      let val = "";
      while (i < n && src[i] !== c) {
        if (src[i] === "\\") { val += src[i] + src[i + 1]; i += 2; } else val += src[i++];
      }
      i++;
      push("str", val, start);
      continue;
    }
    if (c === "`") {
      i++;
      let depth = 0;
      while (i < n && !(src[i] === "`" && depth === 0)) {
        if (src[i] === "\\") { i += 2; continue; }
        if (src[i] === "$" && src[i + 1] === "{") { depth++; i += 2; continue; }
        if (src[i] === "}" && depth > 0) { depth--; i++; continue; }
        i++;
      }
      i++;
      push("tpl", src.slice(start + 1, i - 1), start);
      continue;
    }
    if (c === "/" && regexAllowed()) {
      i++;
      let cls = false;
      while (i < n && (src[i] !== "/" || cls)) {
        if (src[i] === "\\") i++;
        else if (src[i] === "[") cls = true;
        else if (src[i] === "]") cls = false;
        i++;
      }
      i++;
      while (/[a-z]/.test(src[i] || "")) i++;
      push("regex", src.slice(start, i), start);
      continue;
    }
    if (/[A-Za-z_$]/.test(c)) {
      while (i < n && /[\w$]/.test(src[i])) i++;
      push("id", src.slice(start, i), start);
      continue;
    }
    if (/[0-9]/.test(c) || (c === "." && /[0-9]/.test(src[i + 1] || ""))) {
      while (i < n && /[\w.]/.test(src[i])) i++;
      push("num", src.slice(start, i), start);
      continue;
    }
    i++;
    push("p", c, start);
    toks[toks.length - 1].value = c;
  }
  return toks;
}

/** { children: string[], props: [{ name, value }], all: string[], templates: string[] } of a compiled source text (templates = the raw text of the template literals, e.g. the CSS sheets). */
export function literalsOfCode(code) {
  const toks = tokenize(code);
  const children = [];
  const props = [];
  const all = [];
  const templates = [];
  // a stack of open brackets; for h( calls we track the argument index and the tokens of the current argument
  const stack = [];
  const closeOf = { "(": ")", "[": "]", "{": "}" };
  for (let k = 0; k < toks.length; k++) {
    const t = toks[k];
    if (t.type === "tpl") templates.push(t.value);
    if (t.type === "str") {
      all.push(t.value);
      const prev = toks[k - 1];
      const next = toks[k + 1];
      if (prev && prev.value === ":" && toks[k - 2] && toks[k - 2].type === "id" && PROP_NAMES.has(toks[k - 2].value)) props.push({ name: toks[k - 2].value, value: t.value });
      const top = stack[stack.length - 1];
      if (top && top.call && top.arg >= 2 && prev && (prev.value === "," || prev.value === "(") && next && (next.value === "," || next.value === ")")) children.push(t.value);
    }
    if (t.type === "p" && (t.value === "(" || t.value === "[" || t.value === "{")) {
      const prev = toks[k - 1];
      stack.push({ open: t.value, call: t.value === "(" && prev && prev.type === "id" && prev.value === "h" && !(toks[k - 2] && toks[k - 2].value === "."), arg: 0 });
    } else if (t.type === "p" && (t.value === ")" || t.value === "]" || t.value === "}")) {
      stack.pop();
    } else if (t.type === "p" && t.value === ",") {
      const top = stack[stack.length - 1];
      if (top && top.call) top.arg++;
    }
  }
  return { children, props, all, templates };
}

export async function literalsOfFile(path) {
  return literalsOfSource(readFileSync(path, "utf8"));
}

export async function literalsOfSource(src) {
  const out = await transform(src, { loader: "jsx", jsx: "transform", jsxFactory: "h", jsxFragment: "Fragment", charset: "utf8", target: "es2020" });
  return literalsOfCode(out.code);
}

/** True when a text looks like English prose or a label: a word of 2+ letters that is not a CSS / SVG / technical token. */
export function looksEnglish(text) {
  const t = String(text).replace(/\{[A-Z0-9_]+\}/g, " ");
  return /[A-Za-z]{2,}/.test(t);
}
