import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { apiGet } from '../api/client'
import { canPerform, permissionOperation as op } from '../api/consoleSession'

type Observation = {
  jobId: string
  partNumber: string
  software: string
  observedAtUtc: string
  targetConfigurationAcknowledged: boolean
  firmwareUpdateVerified: boolean
}

export function NccFirmwareUpdateObservations({ sessionId }: { sessionId: string }) {
  const [observations, setObservations] = useState<Observation[]>([])
  const [error, setError] = useState(false)
  useEffect(() => {
    let current = true
    setObservations([])
    setError(false)
    void apiGet<{ observations: Observation[] }>(`/api/ncc/sessions/${encodeURIComponent(sessionId)}/firmware-update-observations`)
      .then(response => { if (current) setObservations(response.observations ?? []) })
      .catch(() => { if (current) setError(true) })
    return () => { current = false }
  }, [sessionId])

  if (error) return <p role="alert">Could not load firmware update observations for this session.</p>
  if (!observations.length) return null
  return <section aria-label="Firmware update observations">
    <h2>Firmware update observations</h2>
    {observations.map(row => <div key={row.jobId}>
      <p><strong>{row.firmwareUpdateVerified ? 'Firmware update success (host verification)' : 'Target version reported; configuration verification pending'}</strong></p>
      <dl>
        <dt>Reported controller</dt><dd>{row.partNumber} {row.software}</dd>
        <dt>Reported over NCC at</dt><dd><time dateTime={row.observedAtUtc}>{row.observedAtUtc}</time></dd>
        <dt>Target configuration</dt><dd>{row.targetConfigurationAcknowledged ? 'Acknowledged' : 'Not verified'}</dd>
      </dl>
      <p>This is a correlated host observation, not a terminal-originated alarm or proof of persistent restart and service.</p>
      {canPerform('firmware-jobs', op.read) && <Link to={`/firmware/jobs/${encodeURIComponent(row.jobId)}`}>View update job</Link>}
    </div>)}
  </section>
}
