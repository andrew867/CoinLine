type StatusEvidence = {
  status: number
  simulationMode: boolean
  approvedAtUtc: string | null
  codeTransitionId?: string | null
  incomingAttemptCount?: number
  incomingRetryEligible?: boolean
  firmwareUpdateVerified?: boolean
}

// The legacy status value 4 also represents completed preparation. Do not
// present it as completed delivery without the corresponding evidence.
export function firmwareJobStatus(job: StatusEvidence): string {
  if (job.status === 7) return 'Cancelled'
  if (job.status === 6) return 'Recovery recorded'
  if (job.status === 5) return job.incomingRetryEligible ? 'Incomplete delivery; retry approved' : 'Failed; review evidence'
  if (job.status === 3) return 'Execution in progress'
  if (job.status === 2) return 'Awaiting approval'
  if (job.status === 1) return 'Legacy simulation'
  if (job.status === 0) return 'Draft'
  if (job.status !== 4) return 'Unknown status'
  if (job.simulationMode) return 'Legacy simulation complete'
  if (!job.approvedAtUtc) return 'Preparation complete; awaiting approval'
  if (job.codeTransitionId) {
    if (!job.incomingAttemptCount) return 'Approved; awaiting terminal callback'
    return job.firmwareUpdateVerified ? 'Host update evidence verified' : 'Delivery recorded; review target evidence'
  }
  return 'Approved; review execution evidence'
}
