import { test, expect } from '@playwright/test'
import { signIn } from './auth'

test.beforeEach(async ({ page }) => {
  await signIn(page)
})

test('firmware packages page and live-flash banner', async ({ page }) => {
  await page.goto('/firmware/packages')
  await expect(page.getByRole('heading', { name: 'Firmware packages' })).toBeVisible()
  await expect(page.getByRole('alert').filter({ hasText: /Live firmware update disabled/i })).toBeVisible({
    timeout: 15_000,
  })
})

test('firmware job details retain existing evidence when API available', async ({ page }) => {
  await page.goto('/firmware/jobs')
  await expect(page.getByRole('heading', { name: 'Firmware jobs' })).toBeVisible()
  const link = page.locator('tbody tr a').first()
  if (await link.isVisible().catch(() => false)) {
    await link.click()
    await expect(page.getByRole('heading', { name: 'Firmware job' })).toBeVisible({ timeout: 15_000 })
    await expect(page.getByRole('heading', { name: /Update evidence/ })).toBeVisible()
  } else {
    await expect(page.getByText(/Firmware jobs|Loading/i).first()).toBeVisible()
  }
})
