import { expect, test, type Page } from '@playwright/test';

// Browser smoke tests against the real ASP.NET Core host (Development, development-test sign-in, throw-away database).

async function signIn(page: Page, displayName: string) {
  await page.goto('/');
  await expect(page.getByRole('alert').filter({ hasText: 'DEVELOPMENT TEST SIGN-IN' })).toBeVisible();
  await page.getByRole('button', { name: `Sign in as ${displayName}` }).click();
  await expect(page.getByRole('navigation', { name: 'Main' })).toBeVisible();
}

test('sign-in page reports the configured sign-in mode truthfully', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'Prosirius NOC' })).toBeVisible();
  await expect(page.getByText('DEVELOPMENT TEST SIGN-IN — not for production use.')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Sign in with Microsoft' })).toHaveCount(0);
});

test('dashboard shows not-configured states instead of fabricated values', async ({ page }) => {
  await signIn(page, 'DEV System Administrator');
  await expect(page.getByText('DEVELOPMENT TEST MODE')).toBeVisible();
  const status = page.locator('section', { has: page.getByRole('heading', { name: 'Device status' }) });
  await expect(status.getByText('Not configured')).toBeVisible();
  await expect(status.getByText(/No verified monitoring connector is configured/)).toBeVisible();
  const platforms = page.locator('section', {
    has: page.getByRole('heading', { name: 'Monitoring platform connectivity' }),
  });
  for (const name of ['Utelogy Cloud', 'Crestron XiO Cloud', 'Yealink YMCS', 'MAXHUB Pivot Plus', 'Zoho Desk']) {
    await expect(platforms.getByRole('cell', { name, exact: true })).toBeVisible();
  }
});

test('monitoring pages show truthful empty states and the Utelogy connector status', async ({ page }) => {
  await signIn(page, 'DEV System Administrator');
  const nav = page.getByRole('navigation', { name: 'Main' });
  await nav.getByRole('link', { name: 'Devices' }).click();
  await expect(page.getByRole('heading', { name: 'Monitored devices' })).toBeVisible();
  await expect(page.getByText(/No monitoring records/)).toBeVisible();
  await nav.getByRole('link', { name: 'Alarms' }).click();
  await expect(page.getByText('No alarms.')).toBeVisible();
  await nav.getByRole('link', { name: 'Integrations' }).click();
  const utelogy = page.locator('section', { has: page.getByRole('heading', { name: 'Utelogy Cloud' }) });
  await expect(utelogy.getByText(/^(?!.*Not Live).*Live Verified$/)).toBeVisible();
  // Managing connectors and secrets needs privileged permissions that no role has by default.
  await expect(page.getByText(/requires the IntegrationsManage permission/)).toBeVisible();
  await expect(nav.getByRole('link', { name: 'Secrets' })).toHaveCount(0);
});

test('a granted administrator configures a Utelogy instance without a key and nothing is contacted', async ({
  page,
}) => {
  await signIn(page, 'DEV System Administrator');
  // Grant the privileged integration permission for this test only (the default matrix has none).
  const setPermissions = (extra: string[]) =>
    page.evaluate(async (add) => {
      const matrix = (await (await fetch('/api/access/permission-matrix')).json()) as {
        role: string;
        permissions: string[];
      }[];
      const current = matrix
        .find((r) => r.role === 'SystemAdministrator')!
        .permissions.filter((p) => p !== 'IntegrationsManage' && p !== 'SecretsManage');
      const token = (await (await fetch('/api/auth/antiforgery')).json()).token as string;
      const response = await fetch('/api/access/permission-matrix/SystemAdministrator', {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': token },
        body: JSON.stringify({ permissions: [...current, ...add] }),
      });
      return response.status;
    }, extra);
  expect(await setPermissions(['IntegrationsManage', 'SecretsManage'])).toBe(200);
  try {
    await page.goto('/'); // reload so the client picks up the granted permission

    // The Secrets page explains which Utelogy value to paste and warns about the "Basic ..." header form.
    await page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Secrets' }).click();
    await expect(page.getByText(/paste the raw API key exactly as the U-Manage portal shows it/)).toBeVisible();
    await page.getByLabel(/^Value/).fill('Basic VEVTVC1ub3QtYS1rZXk='); // fake test value, never submitted
    await expect(page.getByRole('alert')).toContainText('not the API key');
    await page.getByLabel(/^Value/).fill('');
    await page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Integrations' }).click();
    const name = `E2E Utelogy ${Date.now().toString().slice(-6)}`;
    await page.getByLabel('Instance name *').fill(name);
    await page.getByRole('button', { name: 'Add instance (disabled)' }).click();
    await page.getByRole('link', { name }).click();
    await expect(page.getByRole('heading', { name })).toBeVisible();
    await expect(page.getByText(/next poll: not scheduled \(disabled\)/)).toBeVisible();
    await expect(page.getByRole('button', { name: 'Test connection' })).toBeDisabled();
    await expect(page.getByText(/has not yet been verified against a live account/)).toHaveCount(0);
    await expect(page.getByText(/No customer is mapped/)).toBeVisible();

    // Enabling without a stored key is refused by the server.
    await page.getByLabel('Enabled (scheduled polling)').check();
    await page.getByRole('button', { name: 'Save' }).click();
    await expect(page.getByRole('alert')).toBeVisible();

    // Undocumented settings are refused too: a non-HTTPS base URL.
    await page.getByLabel('Enabled (scheduled polling)').uncheck();
    await page.getByLabel('Base URL').fill('http://portal.utelogy.com');
    await page.getByRole('button', { name: 'Save' }).click();
    await expect(page.getByRole('alert')).toContainText('baseUrl');

    // Account discovery without a key reports the missing credential (and makes no request to Utelogy).
    const accounts = page.locator('section', { has: page.getByRole('heading', { name: 'Source accounts' }) });
    await accounts.getByRole('button', { name: 'Find accounts' }).click();
    await expect(accounts.getByRole('alert')).toContainText('No Utelogy API key is configured');
  } finally {
    expect(await setPermissions([])).toBe(200);
  }
});

test('administrator creates a customer, site, room and device through individual screens', async ({ page }) => {
  await signIn(page, 'DEV System Administrator');
  const code = `E2E${Date.now().toString().slice(-6)}`;
  await page.getByRole('link', { name: 'Customers' }).click();
  await page.getByRole('button', { name: 'Add customer' }).click();
  await page.getByLabel('Customer name *').fill(`E2E Customer ${code}`);
  await page.getByLabel('Customer code *').fill(code);
  await page.getByRole('button', { name: 'Create customer' }).click();
  await expect(page.getByRole('heading', { name: `E2E Customer ${code}` })).toBeVisible();

  await page.getByRole('button', { name: 'Add site' }).click();
  await page.getByLabel('Site name *').fill('Johannesburg HQ');
  await page.getByRole('button', { name: 'Create site' }).click();
  await page.getByRole('link', { name: 'Johannesburg HQ' }).click();

  await page.getByRole('button', { name: 'Add room' }).click();
  await page.getByLabel('Room name *').fill('Boardroom 1');
  await page.getByRole('button', { name: 'Create room' }).click();
  await page.getByRole('link', { name: 'Boardroom 1' }).click();

  await page.getByRole('button', { name: 'Add device' }).click();
  await page.getByLabel('Device name *').fill('Front display');
  await page.getByLabel('Serial number').fill('SN-E2E-1');
  await page.getByRole('button', { name: 'Create device' }).click();
  await expect(page.getByRole('cell', { name: 'Front display' })).toBeVisible();
  await expect(page.getByRole('cell', { name: 'Manual' })).toBeVisible();

  // Validation errors from the server are shown, not swallowed.
  await page.getByRole('button', { name: 'Add device' }).click();
  await page.getByLabel('Device name *').fill(' ');
  await page.getByRole('button', { name: 'Create device' }).click();
  await expect(page.getByRole('alert')).toContainText('name');
});

test('read-only user can navigate but has no administration actions and is denied by the server', async ({ page }) => {
  await signIn(page, 'DEV Read-Only User');
  const nav = page.getByRole('navigation', { name: 'Main' });
  await expect(nav.getByRole('link', { name: 'Customers' })).toBeVisible();
  for (const hidden of ['Access', 'Settings', 'Audit', 'Integrations']) {
    await expect(nav.getByRole('link', { name: hidden })).toHaveCount(0);
  }
  await nav.getByRole('link', { name: 'Customers' }).click();
  await expect(page.getByRole('button', { name: 'Add customer' })).toHaveCount(0);

  // UI hiding is not authorisation: the API itself refuses the write.
  const status = await page.evaluate(async () => {
    const token = (await (await fetch('/api/auth/antiforgery')).json()).token as string;
    const response = await fetch('/api/customers', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': token },
      body: JSON.stringify({ name: 'Nope', code: 'NOPE', isActive: true }),
    });
    return response.status;
  });
  expect(status).toBe(403);
});

test('dark NOC view renders and rotates through the playlist', async ({ page }) => {
  await signIn(page, 'DEV NOC Engineer');
  await page.getByRole('link', { name: 'NOC view' }).click();
  await expect(page.locator('.theme-noc')).toBeVisible();
  const title = page.locator('.noc-header span[aria-live]');
  await expect(title).toHaveText('Overall NOC');
  await page.getByRole('button', { name: 'Next view' }).click();
  await expect(title).toHaveText('Customer monitoring');
  const background = await page.locator('.theme-noc').evaluate((el) => getComputedStyle(el).backgroundColor);
  expect(background).toBe('rgb(11, 15, 22)');
});

test('dashboard layout customisation persists across reloads', async ({ page }) => {
  await signIn(page, 'DEV Senior NOC Engineer');
  await page.getByRole('button', { name: 'Customise layout' }).click();
  const recent = page.locator('section', { has: page.getByRole('heading', { name: 'Recent monitoring events' }) });
  await recent.getByLabel('Show').uncheck();
  await page.getByRole('button', { name: 'Save layout' }).click();
  await expect(page.getByRole('heading', { name: 'Recent monitoring events' })).toHaveCount(0);
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Critical alarms' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Recent monitoring events' })).toHaveCount(0);
  await page.getByRole('button', { name: 'Customise layout' }).click();
  await page.getByRole('button', { name: 'Reset to default' }).click();
  await expect(page.getByRole('heading', { name: 'Recent monitoring events' })).toBeVisible();
});

test('local account: administrator creates it, user must replace the temporary password, then signs in', async ({
  page,
}) => {
  const userName = `e2e.local.${Date.now().toString().slice(-6)}`;
  const temporary = 'Temporary-E2E-Pass-1'; // fake test value
  const chosen = 'Chosen-E2E-Pass-2'; // fake test value

  await signIn(page, 'DEV System Administrator');
  await page.getByRole('link', { name: 'Access' }).click();
  await page.getByRole('link', { name: 'Local accounts' }).click();
  await page.getByLabel('User name *').fill(userName);
  await page.getByLabel('Display name *').fill('E2E Local User');
  await page.getByLabel(/Temporary password/).fill(temporary);
  await page.getByRole('button', { name: 'Create account' }).click();
  await expect(page.getByRole('cell', { name: userName, exact: true })).toBeVisible();
  await expect(
    page
      .getByRole('row')
      .filter({ hasText: userName })
      .getByText(/Temporary password/),
  ).toBeVisible();
  await page.getByRole('button', { name: 'Sign out' }).click();

  const form = page.getByRole('form', { name: 'Sign in with a local account' });
  await form.getByLabel('User name *').fill(userName);
  await form.getByLabel('Password *').fill('Wrong-Password-000');
  await form.getByRole('button', { name: 'Sign in' }).click();
  await expect(form.getByRole('alert')).toBeVisible();

  await form.getByLabel('Password *').fill(temporary);
  await form.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'Change your password' })).toBeVisible();
  await page.getByLabel('Current password *').fill(temporary);
  await page.getByLabel(/^New password/).fill(chosen);
  await page.getByLabel('Confirm new password *').fill(chosen);
  await page.getByRole('button', { name: 'Change password' }).click();

  await expect(page.getByRole('navigation', { name: 'Main' })).toBeVisible();
  await expect(page.getByText('You are signed in but have no NOC role yet.')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Change password' })).toBeVisible();
});
