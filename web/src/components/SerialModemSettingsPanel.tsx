import { useEffect, useState } from 'react'
import { apiFetch } from '../api/client'
import { canPerform, consoleSession, permissionOperation as op } from '../api/consoleSession'

type Configuration = {
  enabled: boolean; portName: string | null; baudRate: number; nccHost: string; nccPort: number
  flowControl: string; dtrEnable: boolean; rtsEnable: boolean
}
type Saved = { configured: Configuration; effective: Configuration; active: Configuration | null; restartRequired: boolean; environmentOverride: string | null; nccPortOverride: string | null; serialEnabledOverride: string | null; serialPortOverride: string | null }
type Ports = { hostPlatform: string; observedAtUtc: string; ports: string[] }
type Status = { phase: string; note: string; errorKind: string | null }
const headers = { 'Content-Type': 'application/json' }

async function read<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await apiFetch(path, init)
  const body = await response.json() as T & { error?: string }
  if (!response.ok) throw new Error(body.error ?? 'The backend host could not complete this request.')
  return body
}

export function SerialModemSettingsPanel() {
  const [saved, setSaved] = useState<Saved | null>(null)
  const [draft, setDraft] = useState<Configuration | null>(null)
  const [ports, setPorts] = useState<Ports | null>(null)
  const [status, setStatus] = useState<Status | null>(null)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const canRead = canPerform('transport', op.read)
  const canSave = ['Operator', 'Technician', 'Admin'].includes(consoleSession.role() ?? '') && canPerform('transport', op.update)

  async function refresh(initial = false) {
    setBusy(true); setError('')
    try {
      const [configuration, available, current] = await Promise.all([
        read<Saved>('/api/serial-modem/configuration'), read<Ports>('/api/serial-modem/ports'), read<Status>('/api/serial-modem'),
      ])
      setSaved(configuration); setPorts(available); setStatus(current)
      if (initial) setDraft(configuration.configured)
    } catch (failure) { setError(failure instanceof Error ? failure.message : 'Could not load backend serial settings.') }
    finally { setBusy(false) }
  }
  useEffect(() => { if (canRead) void refresh(true) }, [canRead])

  async function save() {
    if (!draft || !canSave || busy) return
    setBusy(true); setError(''); setNotice('')
    try {
      const body = await read<Saved>('/api/serial-modem/configuration', { method: 'PUT', headers, body: JSON.stringify(draft) })
      setSaved(body); setDraft(body.configured)
      setNotice(body.environmentOverride != null || body.nccPortOverride != null || body.serialEnabledOverride != null || body.serialPortOverride != null
        ? 'Saved on the backend host. Server environment overrides remain in effect. Review them before restarting the backend data process. The current connection has not changed.'
        : body.restartRequired ? 'Saved on the backend host. Restart the backend data process to apply these settings. The current connection has not changed.' : 'Saved on the backend host. These settings are already active.')
    } catch (failure) { setError(failure instanceof Error ? failure.message : 'Could not save serial settings.') }
    finally { setBusy(false) }
  }
  if (!canRead) return null
  const selectedNotListed = !!draft?.portName && !!ports && !ports.ports.includes(draft.portName)
  const selectedUnavailable = selectedNotListed && !ports?.ports.some(port => ports.hostPlatform === 'Windows'
    ? port.toUpperCase() === draft?.portName?.toUpperCase() : port === draft?.portName)
  const change = (value: Partial<Configuration>) => { setDraft(current => current ? { ...current, ...value } : current); setNotice('') }
  const dirty = saved && draft && JSON.stringify(saved.configured) !== JSON.stringify(draft)
  return <section aria-labelledby="backend-serial-heading">
    <h2 id="backend-serial-heading">Backend serial modem</h2>
    <p>Choose the device attached to the backend data process. The port list comes from that host, not this browser or the emulator.</p>
    <button type="button" disabled={busy} onClick={() => void refresh(!draft)}>Refresh backend ports and status</button>
    {ports && <p>{ports.hostPlatform} backend, {ports.ports.length} serial ports found. Refreshing does not open a port.</p>}
    {status && <p role="status">Active inlet: {status.phase}. {status.note} {status.errorKind && `Error: ${status.errorKind}.`}</p>}
    {saved?.active && <p>Active device: {saved.active.portName || 'none'}, {saved.active.baudRate} baud, {saved.active.enabled ? 'enabled' : 'disabled'}.</p>}
    {saved?.restartRequired && <p role="status">Effective next-start settings differ from the active process. A backend process restart is required.</p>}
    {saved?.effective && <p>Effective next-start device: {saved.effective.portName || 'none'}, {saved.effective.baudRate} baud, {saved.effective.enabled ? 'enabled' : 'disabled'}.</p>}
    {saved?.serialEnabledOverride != null && <p>The server environment sets SerialModem__Enabled to {saved.serialEnabledOverride}. COINLINE_SERIAL_MODEM takes precedence when present.</p>}
    {saved?.serialPortOverride != null && <p>The server environment sets SerialModem__PortName to {saved.serialPortOverride}. Saving retains the requested selection without replacing this override.</p>}
    {saved?.environmentOverride != null && <p>The server environment forces serial mode {saved.environmentOverride === '1' ? 'on' : saved.environmentOverride === '0' ? 'off' : saved.environmentOverride}. Saving does not change that environment setting.</p>}
    {saved?.nccPortOverride != null && <p>The server environment overrides the NCC port with {saved.nccPortOverride}. Saving does not change that environment setting.</p>}
    {draft && <fieldset disabled={!canSave || busy}>
      <legend>Next-start inlet settings</legend>
      {dirty && <p role="status">Unsaved changes.</p>}
      <label><input type="checkbox" checked={draft.enabled} onChange={event => change({ enabled: event.target.checked })} /> Enable serial inlet on the next process start</label>
      <label>Backend serial port<select value={draft.portName ?? ''} onChange={event => change({ portName: event.target.value || null })}>
        <option value="">Select a port</option>
        {selectedNotListed && <option value={draft.portName!}>{draft.portName} ({selectedUnavailable ? 'saved, unavailable' : 'saved'})</option>}
        {ports?.ports.map(port => <option key={port} value={port}>{port}</option>)}
      </select></label>
      {selectedUnavailable && <p role="status">The saved device is disconnected or unavailable. Its selection is preserved.</p>}
      <label>Baud rate<input type="number" min="1" max="4000000" value={draft.baudRate} onChange={event => change({ baudRate: Number(event.target.value) })} /></label>
      <p>Serial framing: 8 data bits, no parity, 1 stop bit.</p>
      <label>Flow control<select value={draft.flowControl} onChange={event => change({ flowControl: event.target.value })}>
        <option value="none">None</option><option value="hardware">RTS/CTS</option><option value="software">XON/XOFF</option>
      </select></label>
      <label><input type="checkbox" checked={draft.dtrEnable} onChange={event => change({ dtrEnable: event.target.checked })} /> Assert DTR</label>
      <label><input type="checkbox" checked={draft.rtsEnable} disabled={draft.flowControl === 'hardware'} onChange={event => change({ rtsEnable: event.target.checked })} /> Assert RTS when not managed by RTS/CTS</label>
      <label>NCC host<input value={draft.nccHost} onChange={event => change({ nccHost: event.target.value })} /></label>
      <label>NCC port<input type="number" min="1" max="65535" value={draft.nccPort} onChange={event => change({ nccPort: Number(event.target.value) })} /></label>
      <button type="button" onClick={() => void save()}>Save backend serial settings</button>
    </fieldset>}
    {!canSave && <p>An Operator or higher role and transport update permission are required to change these settings.</p>}
    {notice && <p role="status">{notice}</p>}
    {error && <p role="alert">{error}</p>}
  </section>
}
