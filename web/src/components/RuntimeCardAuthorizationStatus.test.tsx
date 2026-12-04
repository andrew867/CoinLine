import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { RuntimeCardAuthorizationStatus } from './RuntimeCardAuthorizationStatus'
import { apiGet } from '../api/client'

vi.mock('../api/client', () => ({ apiGet: vi.fn() }))
afterEach(() => { cleanup(); vi.resetAllMocks() })

it('distinguishes missing authorizer from registered but unverified processor', async () => {
  vi.mocked(apiGet).mockResolvedValueOnce({ runtimeAuthorizationProviderRegistered: false, physicalCardWritesDisabled: true })
  const first = render(<RuntimeCardAuthorizationStatus />)
  expect(await screen.findByText(/Terminal card authorizations will be declined/)).toBeVisible()
  expect(screen.getByText(/Physical card writes are disabled/)).toBeVisible()
  first.unmount()
  vi.mocked(apiGet).mockResolvedValueOnce({ runtimeAuthorizationProviderRegistered: true, physicalCardWritesDisabled: true })
  render(<RuntimeCardAuthorizationStatus />)
  expect(await screen.findByText(/Processor connectivity and settlement readiness are not established/)).toBeVisible()
})

it('does not guess authorization state on an old or unavailable host', async () => {
  vi.mocked(apiGet).mockResolvedValueOnce({ physicalCardWritesDisabled: true })
  const first = render(<RuntimeCardAuthorizationStatus />)
  expect(await screen.findByText(/does not report its runtime authorization provider status/)).toBeVisible()
  first.unmount()
  vi.mocked(apiGet).mockRejectedValueOnce(new Error('unavailable'))
  render(<RuntimeCardAuthorizationStatus />)
  expect(await screen.findByText(/Authorization status could not be loaded/)).toBeVisible()
})

it('describes the opt-in provider as synthetic without promising settlement', async () => {
  vi.mocked(apiGet).mockResolvedValueOnce({ runtimeAuthorizationProviderRegistered: true, labAuthorizationEnabled: true, physicalCardWritesDisabled: true })
  render(<RuntimeCardAuthorizationStatus />)
  expect(await screen.findByText(/Synthetic lab authorization configured/)).toBeVisible()
  expect(screen.getByText(/Only explicitly bound test accounts and local test routes/)).toBeVisible()
  expect(screen.getByText(/Physical card writes are disabled/)).toBeVisible()
})


it('reports separate optional simulated CDR posting without implying reconciliation', async () => {
  vi.mocked(apiGet).mockResolvedValueOnce({ runtimeAuthorizationProviderRegistered: true, labAuthorizationEnabled: true, labSettlementEnabled: true, physicalCardWritesDisabled: true })
  render(<RuntimeCardAuthorizationStatus />)
  expect(await screen.findByText(/Synthetic CDR ledger posting is enabled/)).toBeVisible()
  expect(screen.getByText(/payment reconciliation remains separate/)).toBeVisible()
})

it('names ShadyBank and separates configured route scope from capture', async () => {
  vi.mocked(apiGet).mockResolvedValueOnce({ runtimeAuthorizationProviderRegistered: true, shadyBankAuthorizationEnabled: true,
    shadyBankRouteBindingCount: 2, shadyBankCaptureEnabled: false, physicalCardWritesDisabled: true })
  render(<RuntimeCardAuthorizationStatus />)
  expect(await screen.findByText(/ShadyBank authorization configured/)).toBeVisible()
  expect(screen.getByText(/Current bank connectivity is not established/)).toBeVisible()
  expect(screen.getByText('2 configured terminal/route bindings')).toBeVisible()
  expect(screen.getByText(/Disabled. An approved authorization does not post a purchase/)).toBeVisible()
  expect(screen.getByText(/terminal acceptance and tariff tables are separate/)).toBeVisible()
})

it('labels configured capture without asserting a posted transaction', async () => {
  vi.mocked(apiGet).mockResolvedValueOnce({ runtimeAuthorizationProviderRegistered: true, shadyBankAuthorizationEnabled: true,
    shadyBankRouteBindingCount: 1, shadyBankCaptureEnabled: true, physicalCardWritesDisabled: true })
  render(<RuntimeCardAuthorizationStatus />)
  expect(await screen.findByText('1 configured terminal/route binding')).toBeVisible()
  expect(screen.getByText(/Authorization and capture remain separate/)).toBeVisible()
})

it('does not infer ShadyBank capture or binding count from an older host', async () => {
  vi.mocked(apiGet).mockResolvedValueOnce({ runtimeAuthorizationProviderRegistered: true, shadyBankAuthorizationEnabled: true,
    physicalCardWritesDisabled: true })
  render(<RuntimeCardAuthorizationStatus />)
  expect(await screen.findByText(/ShadyBank authorization configured/)).toBeVisible()
  expect(screen.getAllByText('Not reported by this host')).toHaveLength(3)
})

it('reports zero-charge recovery independently of capture', async () => {
  vi.mocked(apiGet).mockResolvedValueOnce({ runtimeAuthorizationProviderRegistered: true, shadyBankAuthorizationEnabled: true,
    shadyBankCaptureEnabled: false, shadyBankZeroChargeReleaseEnabled: true, physicalCardWritesDisabled: true })
  render(<RuntimeCardAuthorizationStatus />)
  expect(await screen.findByText('Enabled for matched zero-charge uploads on explicit bindings.')).toBeVisible()
  expect(screen.getByText('Disabled. An approved authorization does not post a purchase.')).toBeVisible()
})
