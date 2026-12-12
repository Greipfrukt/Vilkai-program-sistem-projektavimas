import { expect, test } from "@playwright/test";
import { as, createTeam, createUser, pageFor } from "./helpers";

// Web client against the Lo-fi wireframes (Figma "LoFi wireframes", sections 4.1–4.11).

test("4.1 login screen has Log in / Register tabs and a Show password toggle", async ({ page }) => {
  await page.goto("/login");
  await expect(page.getByRole("tab", { name: "Log in" })).toBeVisible();
  await expect(page.getByRole("tab", { name: "Register" })).toBeVisible();
  await page.getByLabel("Password").fill("secret123");
  await page.getByRole("button", { name: "Show" }).click();
  await expect(page.getByLabel("Password")).toHaveAttribute("type", "text");
  await page.getByRole("tab", { name: "Register" }).click();
  await expect(page).toHaveURL(/\/register$/);
});

test("4.3 member list shows role badges and Online / Offline groups", async ({ browser }) => {
  const owner = await createUser("owner");
  const admin = await createUser("admin");
  const team = await createTeam(owner, [admin]);
  await (await as(owner)).patch(`teams/${team.id}/members/${admin.id}`, { data: { role: "ADMIN" } });
  const page = await pageFor(browser, owner);
  await page.goto(`/teams/${team.id}/channels/${team.general}`);
  await expect(page.getByText(/online\s*[—-]\s*1/i)).toBeVisible();
  await expect(page.getByText(/offline\s*[—-]\s*1/i)).toBeVisible();
  await expect(page.getByText(/^owner$/i).first()).toBeVisible();
  await expect(page.getByText(/^admin$/i).first()).toBeVisible();
});

test("4.3 team switcher rail lets the user jump between teams", async ({ browser }) => {
  const user = await createUser("multi");
  const first = await createTeam(user, [], "Alpha");
  await createTeam(user, [], "Beta");
  const page = await pageFor(browser, user);
  await page.goto(`/teams/${first.id}/channels/${first.general}`);
  // The rail shows one entry per team (initials in the wireframe); the other team must be reachable from here.
  await expect(page.getByRole("link", { name: /Beta/ }).or(page.getByTitle("Beta"))).toBeVisible();
});

test("4.3 Owner/Admin see an 'Invite people' shortcut in the workspace", async ({ browser }) => {
  const owner = await createUser("owner");
  const team = await createTeam(owner);
  const page = await pageFor(browser, owner);
  await page.goto(`/teams/${team.id}/channels/${team.general}`);
  await expect(page.getByRole("button", { name: /Invite people/ })).toBeVisible();
});

test("4.7 creating a channel opens it", async ({ browser }) => {
  const owner = await createUser("owner");
  const team = await createTeam(owner);
  const page = await pageFor(browser, owner);
  await page.goto(`/teams/${team.id}/channels/${team.general}`);
  await page.getByRole("button", { name: "Create channel" }).click();
  await page.getByLabel("Name").fill("frontend");
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await expect(page.getByRole("heading", { name: /frontend/ }).or(page.getByText("# frontend").last())).toBeVisible();
  await expect(page).not.toHaveURL(new RegExp(`/channels/${team.general}$`));
});

test("4.11 task board has All / Assigned to me / Open filters", async ({ browser }) => {
  const owner = await createUser("owner");
  const team = await createTeam(owner);
  const page = await pageFor(browser, owner);
  await page.goto(`/teams/${team.id}/tasks`);
  for (const name of ["All", "Assigned to me", "Open"]) {
    await expect(page.getByRole("button", { name, exact: true })).toBeVisible();
  }
});
