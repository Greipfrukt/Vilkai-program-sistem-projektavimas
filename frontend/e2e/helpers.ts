import { execFileSync } from "node:child_process";
import { randomUUID } from "node:crypto";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { expect, request, type APIRequestContext, type Browser, type Page } from "@playwright/test";

const API = "http://localhost:8000/api/v1";
const backendDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../../backend");
const python = process.env.E2E_PYTHON ?? (process.platform === "win32" ? ".venv\\Scripts\\python.exe" : ".venv/bin/python");

export type TestUser = { id: number; tag: string; email: string; password: string; displayName: string; token: string };

/** Unique suffix so every run creates fresh accounts in a shared development database. */
export const uid = () => randomUUID().slice(0, 8);

/** The verification email is only printed to the backend log, so tests confirm the account directly in the database. */
function markVerified(email: string) {
  const code =
    "from django.utils import timezone; from teamspace.infrastructure.persistence.models import User; " +
    `User.objects.filter(email=${JSON.stringify(email)}).update(email_verified_at=timezone.now())`;
  execFileSync(python, ["manage.py", "shell", "-c", code], { cwd: backendDir, stdio: "pipe" });
}

export async function createUser(name: string): Promise<TestUser> {
  const suffix = uid();
  const tag = `${name}_${suffix}`.toLowerCase();
  const email = `${tag}@example.com`;
  const password = "password123";
  const displayName = `${name} ${suffix}`;
  const ctx = await request.newContext();
  const registered = await ctx.post(`${API}/auth/register`, { data: { email, tag, displayName, password } });
  expect(registered.status(), await registered.text()).toBe(201);
  markVerified(email);
  const login = await ctx.post(`${API}/auth/login`, { data: { email, password } });
  expect(login.ok()).toBeTruthy();
  const body = await login.json();
  await ctx.dispose();
  return { id: body.user.id, tag, email, password, displayName, token: body.accessToken };
}

/** REST calls made as a user, for setting up state that is not under test. */
export async function as(user: TestUser): Promise<APIRequestContext> {
  return request.newContext({ baseURL: `${API}/`, extraHTTPHeaders: { Authorization: `Bearer ${user.token}` } });
}

export async function createTeam(owner: TestUser, members: TestUser[] = [], name = "Vilkai") {
  const api = await as(owner);
  const team = await (await api.post("teams", { data: { name } })).json();
  const invite = await (await api.post(`teams/${team.id}/invites`)).json();
  for (const member of members) {
    const joined = await (await as(member)).post("invites/join", { data: { code: invite.code } });
    expect(joined.ok()).toBeTruthy();
  }
  return { id: team.id as number, general: team.generalChannelId as number, code: invite.code as string };
}

export async function postMessage(user: TestUser, channelId: number, content: string, parentId?: number) {
  const api = await as(user);
  const response = await api.post(`channels/${channelId}/messages`, { data: { content, clientMessageId: randomUUID(), parentId: parentId ?? null } });
  expect(response.ok()).toBeTruthy();
  return response.json();
}

export async function login(page: Page, user: TestUser) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(user.email);
  await page.getByLabel("Password").fill(user.password);
  await page.getByRole("button", { name: "Log in" }).click();
  await expect(page.getByRole("button", { name: "Log out" })).toBeVisible();
  await expect(page.getByText(`@${user.tag}`).first()).toBeVisible();
}

/** Each user needs their own browser context: the refresh cookie is shared by all tabs of one context. */
export async function pageFor(browser: Browser, user: TestUser) {
  const context = await browser.newContext({ viewport: { width: 1280, height: 800 } });
  const page = await context.newPage();
  await login(page, user);
  return page;
}

export const composer = (page: Page) => page.getByPlaceholder(/Write a message/);
