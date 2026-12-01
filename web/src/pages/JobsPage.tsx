import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { ErrorText } from '@/components/form'
import { card, primaryButton } from '@/components/styles'
import { getDiscovery, getJobs, scanNow } from '@/lib/endpoints'
import { formatDateTime } from '@/lib/format'
import type { DiscoveryStatus, JobListItem, JobStatus } from '@/lib/types'

// Scans run in the background on the API; polling shows new jobs as they arrive.
const refetchInterval = 10_000

const statusFilters: { value: JobStatus | ''; label: string }[] = [
  { value: '', label: 'All' },
  { value: 'Screened', label: 'Screened' },
  { value: 'Rejected', label: 'Rejected' },
  { value: 'Discovered', label: 'Discovered' },
]

const statusStyle: Partial<Record<JobStatus, string>> = {
  Screened: 'bg-green-100 text-green-800',
  Rejected: 'bg-slate-200 text-slate-700',
  Discovered: 'bg-amber-100 text-amber-800',
}

const cell = 'px-3 py-2'

export default function JobsPage() {
  const [status, setStatus] = useState<JobStatus | ''>('')
  const jobs = useQuery({ queryKey: ['jobs', status], queryFn: () => getJobs(status), refetchInterval })

  return (
    <div className="space-y-4">
      <ScanPanel />
      <div className="flex items-center gap-3">
        <h1 className="text-lg font-semibold">Jobs</h1>
        <label className="ml-auto flex items-center gap-2 text-sm text-slate-700">
          Status
          <select
            value={status}
            onChange={(e) => setStatus(e.target.value as JobStatus | '')}
            className="rounded-md border border-slate-300 bg-white px-2 py-1.5 text-sm"
          >
            {statusFilters.map((filter) => (
              <option key={filter.label} value={filter.value}>
                {filter.label}
              </option>
            ))}
          </select>
        </label>
      </div>
      {jobs.isPending ? (
        <p>Loading…</p>
      ) : jobs.isError ? (
        <ErrorText error={jobs.error} />
      ) : jobs.data.length === 0 ? (
        <p className="text-sm text-slate-600">
          {status
            ? `No ${status.toLowerCase()} jobs.`
            : 'No jobs yet. Add a saved search and log in to the sites in Settings, then click Scan now.'}
        </p>
      ) : (
        <JobTable jobs={jobs.data} />
      )}
    </div>
  )
}

function ScanPanel() {
  const queryClient = useQueryClient()
  const discovery = useQuery({ queryKey: ['discovery'], queryFn: getDiscovery, refetchInterval })
  const scan = useMutation({
    mutationFn: scanNow,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['discovery'] }),
  })

  return (
    <section aria-label="Scanning" className={`${card} flex flex-wrap items-center gap-3 text-sm`}>
      {discovery.isPending ? (
        <span>Loading…</span>
      ) : discovery.isError ? (
        <ErrorText error={discovery.error} />
      ) : (
        <span className="text-slate-700">{scanSummary(discovery.data)}</span>
      )}
      <button
        type="button"
        className={`${primaryButton} ml-auto`}
        disabled={scan.isPending}
        onClick={() => scan.mutate()}
      >
        Scan now
      </button>
      {scan.isSuccess && (
        <span role="status" className="w-full text-green-700">
          Scan queued. New jobs appear below as they're found.
        </span>
      )}
      {scan.isError && <ErrorText error={scan.error} />}
    </section>
  )
}

function scanSummary({ autoScan, nextScanAt, lastStartedAt, lastFinishedAt }: DiscoveryStatus) {
  const running =
    lastStartedAt !== null && (lastFinishedAt === null || Date.parse(lastStartedAt) > Date.parse(lastFinishedAt))
  const last = running
    ? 'Scanning now…'
    : lastFinishedAt
      ? `Last scan finished ${formatDateTime(lastFinishedAt)}.`
      : 'No scan yet.'
  const next = !autoScan
    ? 'Automatic scans are off.'
    : nextScanAt
      ? `Next automatic scan after ${formatDateTime(nextScanAt)}.`
      : 'First automatic scan within 15 minutes.'
  return `${last} ${next}`
}

function JobTable({ jobs }: { jobs: JobListItem[] }) {
  return (
    <div className="overflow-x-auto rounded-lg border border-slate-200 bg-white">
      <table className="w-full text-left text-sm">
        <thead className="bg-slate-100 text-slate-600">
          <tr>
            <th className={cell}>Job</th>
            <th className={cell}>Location</th>
            <th className={cell}>Salary</th>
            <th className={cell}>Site</th>
            <th className={cell}>Status</th>
            <th className={cell}>Found</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-slate-200">
          {jobs.map((job) => (
            <tr key={job.id} className="align-top">
              <td className={cell}>
                <a href={job.url} target="_blank" rel="noreferrer" className="font-medium hover:underline">
                  {job.title}
                </a>
                <div className="text-slate-600">{job.company}</div>
              </td>
              <td className={cell}>{job.location ?? ''}</td>
              <td className={cell}>{job.salaryText ?? <span className="text-slate-500">Not shown</span>}</td>
              <td className={cell}>{job.source}</td>
              <td className={cell}>
                <span className={`rounded px-1.5 py-0.5 text-xs ${statusStyle[job.status] ?? 'bg-slate-100 text-slate-700'}`}>
                  {job.status}
                </span>
                {job.rejectReason && <div className="mt-1 text-xs text-slate-600">{job.rejectReason}</div>}
              </td>
              <td className={cell}>{formatDateTime(job.discoveredAt)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
