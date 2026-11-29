import { cleanup, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, it, vi } from 'vitest'
import { apiGet } from '../api/client'
import { consoleSession } from '../api/consoleSession'
import { NccFirmwareUpdateObservations } from './NccFirmwareUpdateObservations'

vi.mock('../api/client', () => ({ apiGet: vi.fn() }))
afterEach(() => { cleanup(); vi.resetAllMocks(); consoleSession.clear() })

const report = { jobId: 'update-fixture', partNumber: 'LABNEW', software: 'A002', observedAtUtc: '2026-01-01T00:00:00Z' }

it('does not show a success event for a target report before configuration acknowledgement', async () => {
  vi.mocked(apiGet).mockResolvedValueOnce({ observations: [{ ...report, targetConfigurationAcknowledged: false, firmwareUpdateVerified: false }] })
  render(<MemoryRouter><NccFirmwareUpdateObservations sessionId="pending" /></MemoryRouter>)
  expect(await screen.findByText('LABNEW A002')).toBeVisible()
  expect(screen.getByText(/configuration verification pending/)).toBeVisible()
  expect(screen.queryByText(/Firmware update success/)).not.toBeInTheDocument()
})

it('shows correlated host verification on the post-update NCC session and links the allowed job', async () => {
  consoleSession.save('fixture', '', 'Fixture', 'Operator', { 'firmware-jobs': 1 })
  vi.mocked(apiGet).mockResolvedValueOnce({ observations: [{ ...report, targetConfigurationAcknowledged: true, firmwareUpdateVerified: true }] })
  render(<MemoryRouter><NccFirmwareUpdateObservations sessionId="target-report" /></MemoryRouter>)
  expect(await screen.findByText('Firmware update success (host verification)')).toBeVisible()
  expect(screen.getByText('LABNEW A002')).toBeVisible()
  expect(screen.getByRole('link', { name: 'View update job' })).toHaveAttribute('href', '/firmware/jobs/update-fixture')
  expect(screen.getByText(/not a terminal-originated alarm/)).toBeVisible()
  expect(apiGet).toHaveBeenCalledWith('/api/ncc/sessions/target-report/firmware-update-observations')
})
