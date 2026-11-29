import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { apiFetch, apiGet, apiPost } from '../api/client'
import { consoleSession } from '../api/consoleSession'
import { DialedNumberReview } from './DialedNumberReview'
import { RatingQuoteTool } from './RatingQuoteTool'

vi.mock('../api/client', () => ({ apiFetch: vi.fn(), apiGet: vi.fn(), apiPost: vi.fn() }))
afterEach(() => { cleanup(); vi.resetAllMocks(); consoleSession.clear() })

it('displays area rating feature and competing screening advisories without presenting a selected price', async () => {
  vi.mocked(apiFetch).mockResolvedValueOnce(Response.json({ setRevision: 1, profile: 'Later packed', review: {
    supported: true, reason: null, findings: [{ tableNumber: 26, entry: 'Area-code set rating', interpretation: 'Disabled' },
      { tableNumber: 92, entry: 'Screening rule 1', interpretation: 'Paid toll; rate field 127', rateIndex: 127 },
      { tableNumber: 150, entry: 'Area code', interpretation: 'Code 6: MT73 index 20', rateIndex: 20 }],
    tariffs: [{ index: 127, classification: 'Host-rated inter-area toll', initialSeconds: 0, initialCents: 0, additionalSeconds: 0, additionalCents: 0 }],
    reviewedRecords: [26, 73, 92, 150], missingRecords: [], unreviewedRecords: [], warnings: [
      'MT26 area-code set-based rating is disabled or not established. These MT150 entries are saved settings, not proof that the phone will use them.',
      "MT92 matching paid toll screening and MT150 area-code lookup select different rating references or actions. Changing MT150 alone may not change the caller's quote; review the actual terminal route. The effective rule precedence is not established by this review.",
    ],
  } }))
  render(<MemoryRouter><DialedNumberReview setId="test-set" recordRevision="150:1" /></MemoryRouter>)
  fireEvent.click(screen.getByText('Review a dialed number across saved tables'))
  fireEvent.change(screen.getByLabelText('Test dialed digits'), { target: { value: '12025550123' } })
  fireEvent.click(screen.getByRole('button', { name: 'Review saved configuration' }))
  expect(await screen.findByText(/MT26 area-code set-based rating is disabled/)).toBeVisible()
  expect(screen.getByText(/Changing MT150 alone may not change the caller's quote/)).toBeVisible()
  expect(screen.getByText('Referenced MT73 tariff rows (not selected call price)')).toBeVisible()
  expect(screen.getByText('Host-rated inter-area toll')).toBeVisible()
  expect(screen.getByText('Code 6: MT73 index 20')).toBeVisible()
})

it('shows independent screening, tariffs and missing records, and discards stale results', async () => {
  vi.mocked(apiFetch).mockResolvedValueOnce(new Response(JSON.stringify({ setRevision: 2, profile: 'Later packed', review: {
    supported: true, reason: null, findings: [{ tableNumber: 92, entry: 'Screening rule 1', interpretation: 'Free flag clear', rateIndex: 1 },
      { tableNumber: 139, entry: 'Local exchange', interpretation: 'Configured MT73 index 2', rateIndex: 2 },
      { tableNumber: 150, entry: 'Area code', interpretation: 'Code 1: reject', rateIndex: null }],
    tariffs: [{ index: 1, classification: 'Fixed local charge', initialSeconds: -1, initialCents: 25, additionalSeconds: 0, additionalCents: 0 },
      { index: 2, classification: 'Local measured service', initialSeconds: 60, initialCents: 5, additionalSeconds: 60, additionalCents: 5 }],
    reviewedRecords: [92, 139, 150], missingRecords: [62], unreviewedRecords: [26], warnings: ['Multiple screening candidates match.',
      "MT92 matching paid local screening and MT139 exchange lookup refer to different MT73 rates. Changing the exchange alone may not change the caller's quote; verify the actual terminal route."],
  } })))
  const view = render(<MemoryRouter><DialedNumberReview setId="test-set" recordRevision="92:1" /></MemoryRouter>)
  fireEvent.click(screen.getByText('Review a dialed number across saved tables'))
  const input = screen.getByLabelText('Test dialed digits')
  fireEvent.change(input, { target: { value: '3335550123' } })
  fireEvent.click(screen.getByRole('button', { name: 'Review saved configuration' }))
  expect(await screen.findByText('Fixed local charge')).toBeVisible()
  expect(screen.getByText('25 cents / unlimited')).toBeVisible()
  expect(screen.getByText('Code 1: reject')).toBeVisible()
  expect(screen.getByText(/Missing: MT62/)).toBeVisible()
  expect(screen.getByText(/Changing the exchange alone may not change the caller's quote/)).toBeVisible()
  expect(apiFetch).toHaveBeenCalledWith('/api/tables/sets/test-set/dialed-number-review', expect.objectContaining({ method: 'POST', body: '{"digits":"3335550123"}' }))
  view.rerender(<MemoryRouter><DialedNumberReview setId="test-set" recordRevision="92:2" /></MemoryRouter>)
  await waitFor(() => expect(screen.queryByText('Fixed local charge')).not.toBeInTheDocument())
  vi.mocked(apiFetch).mockResolvedValueOnce(new Response('{}', { status: 500 }))
  fireEvent.click(screen.getByRole('button', { name: 'Review saved configuration' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('HTTP 500')
  fireEvent.change(input, { target: { value: '2374' } })
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
})

it('carries exact digits into a separate explicitly selected published host quote without placing a call', async () => {
  consoleSession.save('fixture-token', '', undefined, 'Admin')
  vi.mocked(apiFetch).mockResolvedValueOnce(Response.json({ setRevision: 1, profile: 'Later packed', review: {
    supported: true, reason: null, findings: [], tariffs: [], reviewedRecords: [], missingRecords: [], unreviewedRecords: [], warnings: [],
  } }))
  vi.mocked(apiGet).mockResolvedValue([
    { id: 'plan-a', name: 'Local default', mode: 1, customerId: null, publishedVersionId: 'a-v1' },
    { id: 'plan-b', name: 'Regional plan', mode: 2, customerId: 'customer-b', publishedVersionId: 'b-v1' },
    { id: 'draft', name: 'Unpublished plan', mode: 1, customerId: null, publishedVersionId: null },
  ])
  vi.mocked(apiPost).mockResolvedValue({ amountUsd: .25, allowed: true, blocked: false, freeCall: false, emergency: false, pricing: null })
  render(<MemoryRouter initialEntries={['/configuration']}><Routes>
    <Route path="/configuration" element={<DialedNumberReview setId="test-set" recordRevision="92:1" />} />
    <Route path="/rating-quote" element={<RatingQuoteTool />} />
  </Routes></MemoryRouter>)
  fireEvent.click(screen.getByText('Review a dialed number across saved tables'))
  fireEvent.change(screen.getByLabelText('Test dialed digits'), { target: { value: '13335550123' } })
  fireEvent.click(screen.getByRole('button', { name: 'Review saved configuration' }))
  const link = await screen.findByRole('link', { name: 'Compare a published host quote for these digits' })
  expect(link).toHaveAttribute('href', '/rating-quote')
  fireEvent.click(link)
  expect(await screen.findByLabelText('Dialed digits')).toHaveValue('13335550123')
  expect(screen.getByRole('button', { name: 'Quote' })).toBeDisabled()
  expect(screen.queryByRole('option', { name: 'Unpublished plan' })).not.toBeInTheDocument()
  expect(apiPost).not.toHaveBeenCalled()
  fireEvent.change(screen.getByLabelText('Rate plan'), { target: { value: 'plan-b' } })
  expect(screen.getByLabelText('Rating mode')).toHaveValue('2')
  expect(screen.getByTestId('rating-quote-customer-id')).toHaveValue('customer-b')
  fireEvent.click(screen.getByRole('button', { name: 'Quote' }))
  expect(await screen.findByRole('heading', { name: 'Estimated charge: $0.25' })).toBeVisible()
  expect(apiPost).toHaveBeenCalledWith('/api/rating/quote', { dialedDigits: '13335550123', mode: 2, ratePlanId: 'plan-b', customerId: 'customer-b', assumedDurationMinutes: 1 })
  fireEvent.change(screen.getByLabelText('Assumed minutes'), { target: { value: '2' } })
  expect(screen.queryByRole('heading', { name: 'Estimated charge: $0.25' })).not.toBeInTheDocument()
})

it('keeps the host quote link unavailable without the necessary console permissions', async () => {
  consoleSession.save('fixture-token', '', undefined, 'Operator', { 'table-records': 1 })
  vi.mocked(apiFetch).mockResolvedValueOnce(Response.json({ setRevision: 1, profile: 'Later packed', review: {
    supported: true, reason: null, findings: [], tariffs: [], reviewedRecords: [], missingRecords: [], unreviewedRecords: [], warnings: [],
  } }))
  render(<MemoryRouter><DialedNumberReview setId="test-set" recordRevision="92:1" /></MemoryRouter>)
  fireEvent.click(screen.getByText('Review a dialed number across saved tables'))
  fireEvent.change(screen.getByLabelText('Test dialed digits'), { target: { value: '2374' } })
  fireEvent.click(screen.getByRole('button', { name: 'Review saved configuration' }))
  expect(await screen.findByText('Saved revision 1 · Later packed')).toBeVisible()
  expect(screen.queryByRole('link', { name: /Compare a published host quote/ })).not.toBeInTheDocument()
  expect(apiGet).not.toHaveBeenCalled()
})
