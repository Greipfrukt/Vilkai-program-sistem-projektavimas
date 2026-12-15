import { expect, test } from "@playwright/test";
import { composer, createTeam, createUser, pageFor, uid } from "./helpers";

// D06 acceptance: "two users can complete register → team → chat → task review flow".
// Passes today; it is the regression guard for the whole happy path.

test("registration form sends the user to the check-email screen", async ({ page }) => {
  const tag = `reg_${uid()}`;
  await page.goto("/register");
  await page.getByLabel("Email").fill(`${tag}@example.com`);
  await page.getByLabel(/^Tag/).fill(tag);
  await page.getByLabel(/^Password/).fill("password123");
  await page.getByRole("button", { name: "Register" }).click();
  await expect(page).toHaveURL(/check-email/);
  await expect(page.getByText(`${tag}@example.com`)).toBeVisible();
});

test("reserved tags are rejected while typing", async ({ page }) => {
  await page.goto("/register");
  await page.getByLabel(/^Tag/).fill("admin");
  await expect(page.getByText("@admin is not available")).toBeVisible();
});

test("owner and member chat live and complete a task review", async ({ browser }) => {
  const owner = await createUser("owner");
  const member = await createUser("member");
  const team = await createTeam(owner, [member]);
  const ownerPage = await pageFor(browser, owner);
  const memberPage = await pageFor(browser, member);

  // Chat: a message from one user appears for the other without reloading.
  await ownerPage.goto(`/teams/${team.id}/channels/${team.general}`);
  await memberPage.goto(`/teams/${team.id}/channels/${team.general}`);
  await composer(memberPage).fill(`hello @${owner.tag}`);
  await composer(memberPage).press("Enter");
  await expect(ownerPage.getByText(`hello @${owner.tag}`)).toBeVisible();

  // Task: owner creates and assigns, member starts and submits, owner approves.
  await ownerPage.goto(`/teams/${team.id}/tasks`);
  await ownerPage.getByRole("button", { name: "New task" }).click();
  await ownerPage.getByLabel("Title").fill("Write API contract");
  await ownerPage.getByLabel(/Assignee/).selectOption({ label: `${member.displayName} (@${member.tag})` });
  await ownerPage.getByRole("button", { name: "Save" }).click();

  await memberPage.goto(`/teams/${team.id}/tasks`);
  await memberPage.getByText("Write API contract").click();
  await memberPage.getByRole("button", { name: /Start/ }).click();
  await memberPage.getByRole("button", { name: "Submit for review" }).click();
  await expect(ownerPage.getByText(/Pending review \(1\)/)).toBeVisible();

  await ownerPage.getByText("Write API contract").click();
  await ownerPage.getByRole("button", { name: "Approve" }).click();
  await expect(memberPage.getByText(/Done \(1\)/)).toBeVisible();

  // The workflow is announced in #general.
  await memberPage.goto(`/teams/${team.id}/channels/${team.general}`);
  await expect(memberPage.getByText(/approved the task “Write API contract”/)).toBeVisible();
});
