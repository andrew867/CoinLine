import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { apiFetch } from '../api/client'
import { SerialModemSettingsPanel } from './SerialModemSettingsPanel'
import { consoleSession } from '../api/consoleSession'

vi.mock('../api/client', () => ({ apiFetch: vi.fn() }))
vi.mock('../api/consoleSession', () => ({ canPerform: () => true, consoleSession: { role: vi.fn(() => 'Operator') }, permissionOperation: { read: 1, update: 2 } }))
afterEach(() => { cleanup(); vi.clearAllMocks(); vi.mocked(consoleSession.role).mockReturnValue('Operator') })

const original = { enabled: false, portName: 'COM3', baudRate: 115200, nccHost: '127.0.0.1', nccPort: 4000,
  flowControl: 'none', dtrEnable: true, rtsEnable: true }

function backend() {
  let configured = { ...original }
  let ports = ['COM3', 'COM9']
  let refuse = false
  vi.mocked(apiFetch).mockImplementation(async (path, request) => {
    if (path.endsWith('/ports')) return Response.json({ hostPlatform: 'Windows', observedAtUtc: '2026-12-04T00:00:00Z', ports })
    if (path.endsWith('/configuration')) {
      if (request?.method === 'PUT') {
        if (refuse) return Response.json({ error: 'The selected port is unavailable. The saved selection has not changed.' }, { status: 400 })
        configured = JSON.parse(String(request.body))
      }
      return Response.json({ configured, active: original, restartRequired: JSON.stringify(configured) !== JSON.stringify(original), environmentOverride: null, nccPortOverride: null })
    }
    return Response.json({ phase: 'off', note: 'Serial modem inlet is off.', errorKind: null })
  })
  return { disconnect: () => { ports = []; refuse = true }, configured: () => configured }
}

it('selects the backend host port, saves its settings and reloads the persisted response without changing active state', async () => {
  const host = backend()
  const panel = render(<SerialModemSettingsPanel />)
  await screen.findByLabelText('Backend serial port')
  fireEvent.change(screen.getByLabelText('Backend serial port'), { target: { value: 'COM9' } })
  fireEvent.change(screen.getByLabelText('Baud rate'), { target: { value: '9600' } })
  fireEvent.click(screen.getByRole('button', { name: 'Save backend serial settings' }))
  await screen.findByText(/Saved on the backend host. Restart/)
  expect(host.configured()).toMatchObject({ portName: 'COM9', baudRate: 9600 })
  expect(screen.getByText(/Active device:/)).toHaveTextContent('COM3, 115200 baud')
  panel.unmount()
  render(<SerialModemSettingsPanel />)
  expect(await screen.findByLabelText('Backend serial port')).toHaveValue('COM9')
  expect(screen.getByLabelText('Baud rate')).toHaveValue(9600)
})

it('refreshes host discovery, preserves a disconnected selection and shows a refusal without fallback', async () => {
  const host = backend()
  render(<SerialModemSettingsPanel />)
  await screen.findByLabelText('Backend serial port')
  host.disconnect()
  fireEvent.click(screen.getByRole('button', { name: 'Refresh backend ports and status' }))
  await screen.findByText(/0 serial ports found/)
  expect(screen.getByLabelText('Backend serial port')).toHaveValue('COM3')
  expect(screen.getByRole('option', { name: 'COM3 (saved, unavailable)' })).toBeInTheDocument()
  fireEvent.click(screen.getByLabelText('Enable serial inlet on the next process start'))
  fireEvent.click(screen.getByRole('button', { name: 'Save backend serial settings' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('unavailable')
  expect(host.configured()).toEqual(original)
  expect(screen.getByLabelText('Backend serial port')).toHaveValue('COM3')
})

it('shows host enumeration errors and permits an explicit refresh retry', async () => {
  backend()
  vi.mocked(apiFetch).mockRejectedValueOnce(new Error('Backend serial enumeration permission denied'))
  render(<SerialModemSettingsPanel />)
  expect(await screen.findByRole('alert')).toHaveTextContent('permission denied')
  fireEvent.click(screen.getByRole('button', { name: 'Refresh backend ports and status' }))
  await waitFor(() => expect(screen.getByLabelText('Backend serial port')).toHaveValue('COM3'))
  expect(screen.queryByRole('alert')).toBeNull()
})

it('keeps a Viewer read-only even when a profile advertises transport update', async () => {
  backend()
  vi.mocked(consoleSession.role).mockReturnValue('Viewer')
  render(<SerialModemSettingsPanel />)
  expect(await screen.findByLabelText('Backend serial port')).toBeDisabled()
  expect(screen.getByRole('button', { name: 'Save backend serial settings' })).toBeDisabled()
  expect(screen.getByText(/An Operator or higher role/)).toBeInTheDocument()
  fireEvent.click(screen.getByRole('button', { name: 'Save backend serial settings' }))
  expect(vi.mocked(apiFetch).mock.calls.some(([, init]) => init?.method === 'PUT')).toBe(false)
})

it('shows saved and effective environment values without a phantom restart warning', async () => {
  backend()
  const implementation = vi.mocked(apiFetch).getMockImplementation()!
  vi.mocked(apiFetch).mockImplementation(async (path, request) => {
    const response = await implementation(path, request)
    if (!path.endsWith('/configuration')) return response
    const body = await response.json()
    const effective = { ...original, enabled: false, portName: 'COM9' }
    return Response.json({ ...body, effective, active: effective, restartRequired: false,
      serialEnabledOverride: 'false', serialPortOverride: 'COM9' })
  })
  render(<SerialModemSettingsPanel />)
  await screen.findByLabelText('Backend serial port')
  expect(screen.getByLabelText('Backend serial port')).toHaveValue('COM3')
  expect(screen.getByText(/Effective next-start device:/)).toHaveTextContent('COM9, 115200 baud, disabled')
  expect(screen.getByText(/SerialModem__Enabled/)).toHaveTextContent('false')
  expect(screen.getByText(/SerialModem__PortName/)).toHaveTextContent('COM9')
  expect(screen.queryByText(/A backend process restart is required/)).toBeNull()
})
