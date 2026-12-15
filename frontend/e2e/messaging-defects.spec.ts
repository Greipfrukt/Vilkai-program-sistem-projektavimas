import { expect, test } from "@playwright/test";
import { as, composer, createTeam, createUser, pageFor, postMessage } from "./helpers";

// Regression tests for integration defects found while testing the running app (Trello E06).

test.describe("composer (C01)", () => {
  test("clears immediately on send and keeps text typed while the request is in flight", async ({ browser }) => {
    const user = await createUser("writer");
    const team = await createTeam(user);
    const page = await pageFor(browser, user);
    // Slow the send down like a real network would.
    await page.route("**/api/v1/channels/*/messages", async (route) => {
      if (route.request().method() === "POST") await new Promise((r) => setTimeout(r, 1500));
      await route.continue();
    });
    await page.goto(`/teams/${team.id}/channels/${team.general}`);
    await composer(page).fill("first message");
    await composer(page).press("Enter");
    await expect(composer(page)).toHaveValue("", { timeout: 300 });
    await composer(page).pressSequentially("second message");
    await composer(page).press("Enter");
    await expect(page.getByText("second message", { exact: true })).toBeVisible({ timeout: 5000 });
    await expect(page.getByText("first message", { exact: true })).toBeVisible();
    await expect(page.getByText("first messagesecond message")).toHaveCount(0);
  });
});

test.describe("composer failures (C01)", () => {
  test("gives the text back when sending fails, and the retry is not duplicated", async ({ browser }) => {
    const user = await createUser("writer");
    const team = await createTeam(user);
    const page = await pageFor(browser, user);
    await page.goto(`/teams/${team.id}/channels/${team.general}`);
    const bodies: string[] = [];
    let fail = true;
    await page.route("**/api/v1/channels/*/messages", async (route) => {
      if (route.request().method() !== "POST") return route.continue();
      bodies.push(route.request().postData() ?? "");
      if (fail) {
        fail = false;
        // The server stored the message but the response was lost.
        const response = await route.fetch();
        await response.body();
        return route.abort("failed");
      }
      return route.continue();
    });
    await composer(page).fill("important update");
    await composer(page).press("Enter");
    await expect(page.getByText(/was not sent/)).toBeVisible();
    await expect(composer(page)).toHaveValue("important update");
    await composer(page).press("Enter");
    await expect(page.getByText(/was not sent/)).toHaveCount(0);
    expect(bodies).toHaveLength(2);
    expect(JSON.parse(bodies[0]).clientMessageId).toBe(JSON.parse(bodies[1]).clientMessageId);
    await page.reload();
    await expect(page.getByText("important update", { exact: true })).toHaveCount(1);
  });
});

test.describe("reply quotes (C03)", () => {
  test("update live when the original message is deleted", async ({ browser }) => {
    const alice = await createUser("alice");
    const bob = await createUser("bob");
    const team = await createTeam(alice, [bob]);
    const original = await postMessage(bob, team.general, "original text to delete");
    await postMessage(alice, team.general, "my answer", original.id);
    const page = await pageFor(browser, alice);
    await page.goto(`/teams/${team.id}/channels/${team.general}`);
    const quote = page.locator("text=my answer").locator("..");
    await expect(quote).toContainText("original text to delete");
    await (await as(bob)).delete(`messages/${original.id}`);
    await expect(quote).toContainText("Message deleted");
  });

  test("update live when the original message is edited", async ({ browser }) => {
    const alice = await createUser("alice");
    const bob = await createUser("bob");
    const team = await createTeam(alice, [bob]);
    const original = await postMessage(bob, team.general, "first wording");
    await postMessage(alice, team.general, "agreed", original.id);
    const page = await pageFor(browser, alice);
    await page.goto(`/teams/${team.id}/channels/${team.general}`);
    const quote = page.locator("text=agreed").locator("..");
    await expect(quote).toContainText("first wording");
    await (await as(bob)).patch(`messages/${original.id}`, { data: { content: "better wording" } });
    await expect(quote).toContainText("better wording");
  });
});

test.describe("notification panel (E02)", () => {
  test("closes with Escape", async ({ browser }) => {
    const user = await createUser("alice");
    const team = await createTeam(user);
    const page = await pageFor(browser, user);
    await page.goto(`/teams/${team.id}/channels/${team.general}`);
    await page.getByRole("button", { name: "Notifications" }).click();
    await expect(page.getByRole("dialog", { name: "Notifications" })).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(page.getByRole("dialog", { name: "Notifications" })).toHaveCount(0);
  });

  test("opens fully visible instead of being clipped by the sidebar", async ({ browser }) => {
    const alice = await createUser("alice");
    const bob = await createUser("bob");
    const team = await createTeam(alice, [bob]);
    await postMessage(bob, team.general, `ping @${alice.tag}`);
    const page = await pageFor(browser, alice);
    await page.goto(`/teams/${team.id}/channels/${team.general}`);
    await page.getByRole("button", { name: "Notifications" }).click();
    const panel = page.getByRole("dialog", { name: "Notifications" });
    await expect(panel).toBeVisible();
    const box = (await panel.boundingBox())!;
    // The point near the panel's right edge must belong to the panel, not to whatever is behind or clipped.
    const hit = await page.evaluate(([x, y]) => {
      const el = document.elementFromPoint(x, y);
      return !!el?.closest("[role=dialog]");
    }, [box.x + box.width - 12, box.y + 20]);
    expect(hit).toBe(true);
    const aside = page.locator("aside");
    const overflows = await aside.evaluate((el) => el.scrollWidth > el.clientWidth);
    expect(overflows).toBe(false);
  });
});
