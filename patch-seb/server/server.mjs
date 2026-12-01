#!/usr/bin/env node
/*
 * patch-seb payload + license server.
 *
 * Layout (relative to this file):
 *   www/patch-seb/manifest.json
 *   www/patch-seb/Resources/{x64,x86}/*
 *   www/patch-seb/versions/<SEBVersion>/{manifest.json,Resources/...}
 *   www/3.10.1/patch-seb/{manifest.json,Resources/...}
 *   licenses.json
 *   logs/access.log
 *
 * Env:
 *   SEBPATCH_PORT      default 8095
 *   SEBPATCH_ROOT      default <dir of this file>/www
 *   SEBPATCH_DATA      default <dir of this file>/licenses.json
 *   SEBPATCH_TLS_CERT  / SEBPATCH_TLS_KEY   pem paths, enables https
 *
 * CLI:
 *   node server.mjs --mint <days> [--hwid <id|any>] [--note <text>]
 *   node server.mjs --list
 *   node server.mjs --revoke <key>
 */

import { createServer as createHttpServer } from "node:http";
import { createServer as createHttpsServer } from "node:https";
import { readFile, writeFile, rename, mkdir, stat } from "node:fs/promises";
import { readFileSync, existsSync } from "node:fs";
import { randomBytes, timingSafeEqual, createHash } from "node:crypto";
import { dirname, join, normalize, extname, sep } from "node:path";
import { fileURLToPath } from "node:url";
import { argv, env, exit, exitCode } from "node:process";

const HERE = dirname(fileURLToPath(import.meta.url));
const PORT = Number(env.SEBPATCH_PORT ?? 8095);
const PORT_ALT = Number(env.SEBPATCH_PORT_ALT ?? 80);
const ROOT = env.SEBPATCH_ROOT ?? join(HERE, "www");
const DATA = env.SEBPATCH_DATA ?? join(HERE, "licenses.json");
const LOG = join(HERE, "logs", "access.log");

const MIME = {
	".json": "application/json; charset=utf-8",
	".txt": "text/plain; charset=utf-8",
	".md": "text/markdown; charset=utf-8",
	".html": "text/html; charset=utf-8",
	".exe": "application/octet-stream",
	".dll": "application/octet-stream",
	".reg": "application/octet-stream",
	".ico": "image/x-icon",
};

/* ------------------------------------------------------------------ state */

let db = { version: 1, keys: {} };

async function loadDb() {
	try {
		db = JSON.parse(await readFile(DATA, "utf8"));
	} catch {
		db = { version: 1, keys: {} };
	}
}

async function saveDb() {
	const tmp = `${DATA}.${process.pid}.tmp`;
	await mkdir(dirname(DATA), { recursive: true });
	await writeFile(tmp, JSON.stringify(db, null, 2));
	await rename(tmp, DATA);
}

function sha256(value) {
	return createHash("sha256").update(value).digest("hex");
}

/* -------------------------------------------------------------- licensing */

const attempts = new Map(); // ip -> { count, reset }

function rateLimited(ip) {
	const now = Date.now();
	const slot = attempts.get(ip) ?? { count: 0, reset: now + 60_000 };

	if (now > slot.reset) {
		slot.count = 0;
		slot.reset = now + 60_000;
	}

	slot.count += 1;
	attempts.set(ip, slot);

	return slot.count > 30;
}

function normalizeKey(key) {
	return String(key ?? "").trim().toUpperCase();
}

async function activate(body, ip) {
	await loadDb(); // CLI mints/revokes in a separate process; always read fresh

	if (rateLimited(ip)) {
		return { status: 429, payload: { ok: false, reason: "too many attempts" } };
	}

	const key = normalizeKey(body.key);
	const hwid = String(body.hwid ?? "").trim();

	if (!key || !hwid) {
		return { status: 400, payload: { ok: false, reason: "key and hwid are required" } };
	}

	const entry = db.keys[key];

	if (!entry || entry.revoked) {
		return { status: 200, payload: { ok: false, reason: "invalid key" } };
	}

	const expiresAt = Date.parse(entry.expiresAt);

	if (!Number.isFinite(expiresAt) || Date.now() >= expiresAt) {
		return { status: 200, payload: { ok: false, reason: "expired" } };
	}

	if (entry.hwid && entry.hwid !== "any" && entry.hwid !== hwid) {
		return { status: 200, payload: { ok: false, reason: "hwid mismatch" } };
	}

	if (!entry.hwid) {
		entry.hwid = hwid;
		entry.activatedAt = new Date().toISOString();
		await saveDb();
	}

	entry.lastSeenAt = new Date().toISOString();
	await saveDb();

	return { status: 200, payload: { ok: true, expiresAt } };
}

/* ------------------------------------------------------------------ static */

function resolveStatic(urlPath) {
	let path = decodeURIComponent(urlPath.split("?")[0]);
	path = path.replaceAll("\\", "/");

	if (path.endsWith("/")) {
		path += "index.html";
	}

	const target = normalize(join(ROOT, path));

	if (!target.startsWith(ROOT + sep) && target !== ROOT) {
		return null;
	}

	if (target.includes(`${sep}.`)) {
		return null;
	}

	return target;
}

async function serveStatic(req, res) {
	const target = resolveStatic(req.url);

	if (!target) {
		return send(res, 400, "bad path");
	}

	let info;

	try {
		info = await stat(target);
	} catch {
		return send(res, 404, "not found");
	}

	if (!info.isFile()) {
		return send(res, 404, "not found");
	}

	const body = await readFile(target);

	res.writeHead(200, {
		"Content-Type": MIME[extname(target).toLowerCase()] ?? "application/octet-stream",
		"Content-Length": body.length,
		"Cache-Control": "no-cache",
		"X-Content-Type-Options": "nosniff",
	});

	res.end(body);
}

/* -------------------------------------------------------------------- http */

function send(res, status, text) {
	res.writeHead(status, { "Content-Type": "text/plain; charset=utf-8" });
	res.end(text);
}

function json(res, status, payload) {
	const body = JSON.stringify(payload);
	res.writeHead(status, {
		"Content-Type": "application/json; charset=utf-8",
		"Content-Length": Buffer.byteLength(body),
	});
	res.end(body);
}

function readBody(req, limit = 8 * 1024) {
	return new Promise((resolve, reject) => {
		const chunks = [];
		let size = 0;

		req.on("data", (chunk) => {
			size += chunk.length;

			if (size > limit) {
				reject(new Error("body too large"));
				req.destroy();
				return;
			}

			chunks.push(chunk);
		});

		req.on("end", () => resolve(Buffer.concat(chunks).toString("utf8")));
		req.on("error", reject);
	});
}

async function log(line) {
	try {
		await mkdir(dirname(LOG), { recursive: true });
		await writeFile(LOG, `${new Date().toISOString()} ${line}\n`, { flag: "a" });
	} catch {
		/* logging must never take the server down */
	}
}

async function handler(req, res) {
	const ip = req.socket.remoteAddress ?? "?";

	if (req.method === "POST" && req.url.startsWith("/api/activate")) {
		let body;

		try {
			body = JSON.parse(await readBody(req));
		} catch {
			return json(res, 400, { ok: false, reason: "invalid json" });
		}

		const result = await activate(body, ip);
		const key = normalizeKey(body.key);

		await log(`activate ip=${ip} key=${key ? sha256(key).slice(0, 12) : "-"} hwid=${String(body.hwid ?? "").slice(0, 12)} -> ${result.payload.ok ? "ok" : result.payload.reason}`);

		return json(res, result.status, result.payload);
	}

	if (req.method === "GET" && (req.url === "/api/health" || req.url === "/health")) {
		return json(res, 200, {
			ok: true,
			service: "patch-seb",
			keys: Object.keys(db.keys).length,
			root: ROOT,
		});
	}

	if (req.method === "GET" && (req.url === "/" || req.url === "/index.html")) {
		const body = `<!doctype html>
<meta charset="utf-8"><title>nznt</title>
<style>body{background:#111;color:#ddd;font:14px ui-monospace,monospace;padding:2rem;line-height:1.7}a{color:#7fd}</style>
<h2>nznt payload host</h2>
<ul>
<li><a href="/seb-mac/install.sh">seb-mac/install.sh</a> — macOS patcher</li>
<li><a href="/download/patch-seb.exe">download/patch-seb.exe</a> — Windows patcher (3.10.3.960)</li>
<li><a href="/patch-seb/manifest.json">patch-seb/manifest.json</a></li>
<li><a href="/api/health">api/health</a></li>
</ul>`;
		res.writeHead(200, { "Content-Type": "text/html; charset=utf-8", "Content-Length": Buffer.byteLength(body) });
		return res.end(body);
	}

	if (req.method === "GET" || req.method === "HEAD") {
		const started = Date.now();

		res.on("finish", () => {
			log(`static ip=${ip} ${req.method} ${req.url} -> ${res.statusCode} ${Date.now() - started}ms`);
		});

		return serveStatic(req, res);
	}

	return send(res, 405, "method not allowed");
}

/* --------------------------------------------------------------------- cli */

function mint(days, hwid, note) {
	const key = `SEB-${randomBytes(4).toString("hex").toUpperCase()}-${randomBytes(4).toString("hex").toUpperCase()}-${randomBytes(4).toString("hex").toUpperCase()}`;
	const expiresAt = new Date(Date.now() + days * 86_400_000).toISOString();

	return { key, entry: { hwid: hwid && hwid !== "any" ? hwid : null, expiresAt, createdAt: new Date().toISOString(), note: note ?? null } };
}

async function main() {
	await loadDb();

	if (argv[2] === "--mint") {
		const days = Number(argv[3] ?? 30);

		if (!Number.isFinite(days) || days <= 0) {
			console.error("usage: server.mjs --mint <days> [--hwid <id|any>] [--note <text>]");
			return exit(2);
		}

		const hwid = argv.includes("--hwid") ? argv[argv.indexOf("--hwid") + 1] : null;
		const note = argv.includes("--note") ? argv[argv.indexOf("--note") + 1] : null;
		const { key, entry } = mint(days, hwid, note);

		db.keys[key] = entry;
		await saveDb();

		console.log(key);
		return exit(0);
	}

	if (argv[2] === "--list") {
		for (const [key, entry] of Object.entries(db.keys)) {
			console.log(`${key}\t${entry.expiresAt}\t${entry.hwid ?? "unbound"}\t${entry.revoked ? "REVOKED" : "active"}`);
		}

		return exit(0);
	}

	if (argv[2] === "--revoke") {
		const key = normalizeKey(argv[3]);

		if (!db.keys[key]) {
			console.error("unknown key");
			return exit(2);
		}

		db.keys[key].revoked = true;
		await saveDb();
		console.log(`revoked ${key}`);
		return exit(0);
	}

	const handlerFn = handler;
	const tls = env.SEBPATCH_TLS_CERT && env.SEBPATCH_TLS_KEY;

	const listen = (port) => {
		const server = tls
			? createHttpsServer({ cert: readFileSync(env.SEBPATCH_TLS_CERT), key: readFileSync(env.SEBPATCH_TLS_KEY) }, handlerFn)
			: createHttpServer(handlerFn);

		server.on("error", (error) => {
			console.error(`port ${port}: ${error.code ?? error.message}${error.code === "EACCES" ? " (needs elevation; 8095 still serves)" : ""}`);
		});

		server.listen(port, "0.0.0.0", () => {
			console.log(`listening on ${tls ? "https" : "http"}://0.0.0.0:${port}`);
		});

		return server;
	};

	console.log(`root=${ROOT} data=${DATA}`);

	const servers = [listen(PORT)];

	if (PORT_ALT && PORT_ALT !== PORT) {
		servers.push(listen(PORT_ALT));
	}

	const shutdown = () => {
		for (const server of servers) {
			server.close();
		}

		exit(0);
	};

	process.on("SIGINT", shutdown);
	process.on("SIGTERM", shutdown);
}

if (existsSync(DATA)) {
	/* no-op, loadDb handles it */
}

main();
