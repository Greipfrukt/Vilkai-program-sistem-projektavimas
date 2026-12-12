import { expect, test } from "@playwright/test";
import { composer, createTeam, createUser, login } from "./helpers";

// Trello A02 (responsive web app) and wireframe section 4.10 (custom HTTP error pages).

test.describe("phone layout (A02, wireframe 4.3 mobile)", () => {
  test.use({ viewport: { width: 375, height: 812 }, isMobile: true, hasTouch: true });

  test("channel view fits a 375px screen", async ({ page }) => {
    const user = await createUser("phone");
    const team = await createTeam(user);
    await login(page, user);
    await page.goto(`/teams/${team.id}/channels/${team.general}`);
    await expect(composer(page)).toBeVisible();
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBeLessThanOrEqual(0);
    const composerBox = (await composer(page).boundingBox())!;
    expect(composerBox.width).toBeGreaterThanOrEqual(250);
    // The channel list is a drawer on phones: hidden until opened, closed again after navigating.
    await expect(page.locator("aside")).toBeHidden();
    await page.getByRole("button", { name: "Open navigation" }).click();
    await expect(page.locator("aside")).toBeVisible();
    await page.getByRole("link", { name: /Task board/ }).click();
    await expect(page).toHaveURL(/\/tasks$/);
    await expect(page.locator("aside")).toBeHidden();
    const boardOverflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(boardOverflow).toBeLessThanOrEqual(0);
  });

  test("team list and calendar fit a 375px screen", async ({ page }) => {
    const user = await createUser("phone");
    await login(page, user);
    for (const url of ["/", "/calendar", "/profile"]) {
      await page.goto(url);
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
      expect(overflow, url).toBeLessThanOrEqual(0);
    }
  });
});

test.describe("error pages (wireframe 4.10)", () => {
  test("unknown address shows a 404 page with a way back", async ({ page }) => {
    const user = await createUser("lost");
    await login(page, user);
    await page.goto("/this/page/does/not/exist");
    await expect(page.getByText("404")).toBeVisible();
    await expect(page.getByText("Page not found")).toBeVisible();
    await page.getByRole("button", { name: "Back to team list" }).or(page.getByRole("link", { name: "Back to team list" })).click();
    await expect(page).toHaveURL("/");
  });

  test("a team the user is not in shows a 'No access' page", async ({ page }) => {
    const owner = await createUser("owner");
    const stranger = await createUser("stranger");
    const team = await createTeam(owner);
    await login(page, stranger);
    await page.goto(`/teams/${team.id}/channels/${team.general}`);
    await expect(page.getByText("No access")).toBeVisible();
    await expect(page.getByText("Back to team list")).toBeVisible();
  });

  test("a missing channel offers a way back", async ({ page }) => {
    const user = await createUser("lost");
    const team = await createTeam(user);
    await login(page, user);
    await page.goto(`/teams/${team.id}/channels/999999`);
    await expect(page.getByText(/not found/i)).toBeVisible();
    await expect(page.getByText("Back to team list")).toBeVisible();
  });

  test("lost connection to the server shows a retry page", async ({ page }) => {
    const user = await createUser("offline");
    await login(page, user);
    await page.route("**/api/v1/teams", (route) => route.fulfill({ status: 500, body: "{}" }));
    await page.goto("/");
    await expect(page.getByText("Something went wrong")).toBeVisible();
    await expect(page.getByRole("button", { name: "Retry" })).toBeVisible();
  });
});
