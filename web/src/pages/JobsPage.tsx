import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Fragment, useRef, useState } from 'react'
import { ErrorText } from '@/components/form'
import { card, primaryButton, secondaryButton } from '@/components/styles'
import { approveJob, getDiscovery, getJob, getJobs, resumeScans, resumeUrl, scanNow } from '@/lib/endpoints'
import { formatDateTime } from '@/lib/format'
import type {
  ApplyOutcome,
  AttemptItem,
  DiscoveryStatus,
  FullScoreDetail,
  JobListItem,
  JobStatus,
  ScoreBreakdown,
} from '@/lib/types'

const refetchInterval = 10_000

const statusLabel: Partial<Record<JobStatus, string>> = {
  BelowThreshold: 'Below threshold',
  NeedsManual: 'Needs manual',
}

const labelOf = (status: JobStatus) => statusLabel[status] ?? status

const statusFilters: { value: JobStatus | ''; label: string }[] = [
  { value: '', label: 'All' },
  ...(
    [
      'Notified',
      'Approved',
      'Tailored',
      'Applying',
      'Applied',
      'NeedsManual',
      'Failed',
      'Declined',
      'Scored',
      'BelowThreshold',
      'Screened',
      'Rejected',
      'Discovered',
    ] as const
  ).map((value) => ({
    value,
    label: labelOf(value),
  })),
]

const statusStyle: Partial<Record<JobStatus, string>> = {
  Notified: 'bg-violet-100 text-violet-800',
  Approved: 'bg-emerald-100 text-emerald-800',
  Tailored: 'bg-teal-100 text-teal-800',
  Applying: 'bg-sky-100 text-sky-800',
  Applied: 'bg-emerald-200 text-emerald-900',
  NeedsManual: 'bg-orange-100 text-orange-800',
  Failed: 'bg-red-100 text-red-800',
  Declined: 'bg-slate-200 text-slate-700',
  Scored: 'bg-blue-100 text-blue-800',
  BelowThreshold: 'bg-slate-100 text-slate-700',
  Screened: 'bg-green-100 text-green-800',
  Rejected: 'bg-slate-200 text-slate-700',
  Discovered: 'bg-amber-100 text-amber-800',
}

type SortOrder = 'score' | 'newest'

const byScore = (a: JobListItem, b: JobListItem) => (b.score ?? -1) - (a.score ?? -1)

const breakdownParts: { key: keyof ScoreBreakdown; label: string }[] = [
  { key: 'skills', label: 'Skills' },
  { key: 'seniority', label: 'Seniority' },
  { key: 'domain', label: 'Domain' },
  { key: 'locationSalary', label: 'Location and salary' },
]

const cell = 'px-3 py-4'
const tableButton = `${secondaryButton} cursor-pointer bg-white text-xs font-medium disabled:cursor-wait disabled:opacity-50`
const select = 'rounded-md border border-slate-300 bg-white px-2 py-1.5 text-sm'

export default function JobsPage() {
  const [status, setStatus] = useState<JobStatus | ''>('')
  const [sort, setSort] = useState<SortOrder>('score')
  const jobs = useQuery({ queryKey: ['jobs', status], queryFn: () => getJobs(status), refetchInterval })

  return (
    <div className="space-y-4">
      <ScanPanel />
      <div className="flex flex-wrap items-center gap-3">
        <h1 className="text-lg font-semibold">Jobs</h1>
        <label className="ml-auto flex items-center gap-2 text-sm text-slate-700">
          Sort by
          <select value={sort} onChange={(e) => setSort(e.target.value as SortOrder)} className={select}>
            <option value="score">Score</option>
            <option value="newest">Newest</option>
          </select>
        </label>
        <label className="flex items-center gap-2 text-sm text-slate-700">
          Status
          <select value={status} onChange={(e) => setStatus(e.target.value as JobStatus | '')} className={select}>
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
            ? `No ${labelOf(status).toLowerCase()} jobs.`
            : 'No jobs yet. Add a saved search and log in to the sites in Settings, then click Scan now.'}
        </p>
      ) : (
        <JobTable jobs={sort === 'score' ? jobs.data.toSorted(byScore) : jobs.data} />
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
  const resume = useMutation({
    mutationFn: resumeScans,
    onSuccess: (status) => queryClient.setQueryData(['discovery'], status),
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
      {discovery.data?.paused && (
        <button
          type="button"
          className={`${secondaryButton} ml-auto`}
          disabled={resume.isPending}
          onClick={() => resume.mutate()}
        >
          Resume
        </button>
      )}
      <button
        type="button"
        className={`${primaryButton} ${discovery.data?.paused ? '' : 'ml-auto'}`}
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
      {(scan.isError || resume.isError) && <ErrorText error={scan.error ?? resume.error} />}
    </section>
  )
}

function scanSummary({ autoScan, paused, nextScanAt, lastStartedAt, lastFinishedAt }: DiscoveryStatus) {
  const running =
    lastStartedAt !== null && (lastFinishedAt === null || Date.parse(lastStartedAt) > Date.parse(lastFinishedAt))
  const last = running
    ? 'Scanning now…'
    : lastFinishedAt
      ? `Last scan finished ${formatDateTime(lastFinishedAt)}.`
      : 'No scan yet.'
  const next = paused
    ? 'Automatic scans are paused.'
    : !autoScan
      ? 'Automatic scans are off.'
      : nextScanAt
        ? `Next automatic scan after ${formatDateTime(nextScanAt)}.`
        : 'First automatic scan within 15 minutes.'
  return `${last} ${next}`
}

function JobTable({ jobs }: { jobs: JobListItem[] }) {
  const [openId, setOpenId] = useState<number | null>(null)

  return (
    <div className="overflow-x-auto rounded-lg border border-slate-200 bg-white">
      <table className="w-full min-w-[60rem] table-fixed text-left text-sm wrap-anywhere">
        <thead className="border-b border-slate-200 bg-slate-100 text-[13px] text-slate-600 [&_th]:py-3 [&_th]:font-semibold">
          <tr>
            <th className={`${cell} w-20 text-center`}>Score</th>
            <th className={cell}>Job</th>
            <th className={`${cell} w-30`}>Location</th>
            <th className={`${cell} w-42`}>Salary</th>
            <th className={`${cell} w-22`}>Site</th>
            <th className={`${cell} w-37`}>Status</th>
            <th className={`${cell} w-28`}>Found</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-slate-200">
          {jobs.map((job) => {
            const open = openId === job.id
            const detailsId = `score-details-${job.id}`
            return (
              <Fragment key={job.id}>
                <tr className={`align-top hover:bg-slate-50 ${open ? 'bg-slate-50' : ''}`}>
                  <td className={`${cell} text-center`}>
                    {job.score === null ? (
                      <span className="text-slate-500">–</span>
                    ) : (
                      <div className="flex flex-col items-center gap-1.5">
                        <span className="text-lg leading-5 font-semibold tabular-nums">{job.score}</span>
                        <button
                          type="button"
                          className={tableButton}
                          aria-expanded={open}
                          aria-controls={detailsId}
                          onClick={() => setOpenId(open ? null : job.id)}
                        >
                          {open ? 'Hide' : 'Why?'}
                        </button>
                      </div>
                    )}
                  </td>
                  <td className={cell}>
                    <a href={job.url} target="_blank" rel="noreferrer" className="inline-block font-semibold text-balance hover:underline">
                      {job.title}
                    </a>
                    {job.company.trim() && (
                      <a
                        href={`https://www.google.com/search?q=${encodeURIComponent(job.company.trim())}+company+size+employee+count+industry+headquarters`}
                        target="_blank"
                        rel="noopener noreferrer"
                        title="Search Google for company size, employee count, industry and headquarters in a new tab"
                        className="mt-1 block w-fit text-[13px] text-pretty text-slate-600 hover:underline focus-visible:underline"
                      >
                        {job.company}
                      </a>
                    )}
                    {job.applyLabel && <div className="mt-1 text-xs text-slate-500">{job.applyLabel}</div>}
                  </td>
                  <td className={`${cell} text-[13px] text-slate-700`}>{job.location ?? ''}</td>
                  <td className={`${cell} text-[13px] text-pretty text-slate-500 tabular-nums first-line:font-medium first-line:text-slate-900`}>
                    {job.salaryText ?? <span className="text-slate-500">Not shown</span>}
                  </td>
                  <td className={`${cell} text-[13px] text-slate-700`}>{job.source}</td>
                  <td className={cell}>
                    <span
                      className={`inline-block rounded px-2 py-0.5 text-xs font-medium ${statusStyle[job.status] ?? 'bg-slate-100 text-slate-700'}`}
                    >
                      {labelOf(job.status)}
                    </span>
                    {job.rejectReason && <div className="mt-1 text-xs text-slate-600">{job.rejectReason}</div>}
                    <JobActions job={job} />
                  </td>
                  <td className={`${cell} text-[13px] text-balance text-slate-500 tabular-nums first-line:text-slate-700`}>
                    {formatDateTime(job.discoveredAt)}
                  </td>
                </tr>
                {open && (
                  <tr id={detailsId}>
                    <td colSpan={7} className="bg-slate-50 p-4 text-[13px] leading-5 text-slate-700 [&_h2]:font-semibold [&_h2]:text-slate-900">
                      <ScoreDetails job={job} />
                    </td>
                  </tr>
                )}
              </Fragment>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}

const approvable: JobStatus[] = ['Notified', 'BelowThreshold']
const withResume: JobStatus[] = ['Tailored', 'Applying', 'Applied', 'NeedsManual', 'Failed']

const outcomeLabel: Record<ApplyOutcome, string> = {
  Applied: 'Applied',
  Failed: 'Failed',
  NeedsManual: 'Sent to you to apply yourself',
  NeedsAnswer: 'Stopped at a question',
  DryRun: 'Dry run: filled, not sent',
  Unconfirmed: 'Submitted, not confirmed: check the site',
  Cancelled: 'Interrupted',
}

function JobMessage({ text }: { text: string }) {
  const dialog = useRef<HTMLDialogElement>(null)
  if (text.length <= 80) return text

  const preview = text.replace(/\s+https?:\/\/.*/is, '').slice(0, 60).trimEnd()
  return (
    <>
      <button
        type="button"
        aria-haspopup="dialog"
        title="View full message"
        className="cursor-pointer text-left underline decoration-dotted underline-offset-2 hover:decoration-solid"
        onClick={() => dialog.current?.showModal()}
      >
        {preview}…
      </button>
      <dialog
        ref={dialog}
        aria-label="Full message"
        className="m-auto w-[min(44rem,92vw)] rounded-xl border border-slate-200 bg-white p-5 text-sm text-slate-700 shadow-xl backdrop:bg-slate-900/30"
      >
        <div className="mb-4 flex items-center justify-between">
          <h2 className="font-semibold text-slate-900">Full message</h2>
          <button type="button" className={tableButton} onClick={() => dialog.current?.close()}>Close</button>
        </div>
        <p tabIndex={0} className="max-h-[60dvh] overflow-y-auto overscroll-contain rounded-lg bg-slate-50 p-4 leading-6 whitespace-pre-wrap wrap-anywhere">
          {text}
        </p>
      </dialog>
    </>
  )
}

function JobActions({ job }: { job: JobListItem }) {
  const queryClient = useQueryClient()
  const approve = useMutation({
    mutationFn: () => approveJob(job.id),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['jobs'] }),
  })

  return (
    <>
      {job.failReason && <div className="mt-1 text-xs text-red-800"><JobMessage text={job.failReason} /></div>}
      {withResume.includes(job.status) && (
        <a
          href={resumeUrl(job.id)}
          target="_blank"
          rel="noreferrer"
          className="mt-1 block text-xs text-blue-700 hover:underline"
        >
          Resume PDF
        </a>
      )}
      {approvable.includes(job.status) && (
        <button
          type="button"
          className={`${tableButton} mt-2 block`}
          disabled={approve.isPending}
          aria-label={`Approve ${job.title}`}
          onClick={() => approve.mutate()}
        >
          Approve
        </button>
      )}
      {approve.isError && <ErrorText error={approve.error} />}
    </>
  )
}

function ScoreDetails({ job }: { job: JobListItem }) {
  const detail = useQuery({ queryKey: ['job', job.id], queryFn: () => getJob(job.id) })

  if (detail.isPending) return <p>Loading…</p>
  if (detail.isError) return <ErrorText error={detail.error} />

  const { quickScore, fullScore, attempts } = detail.data
  if (!fullScore) {
    return (
      <div className="space-y-3">
        <p className="text-slate-700">
          {quickScore === null
            ? 'Not scored yet.'
            : `Quick score ${quickScore}: a clear misfit, so it wasn't given a full score.`}
        </p>
        <Attempts job={job} attempts={attempts} />
      </div>
    )
  }

  return (
    <div className="divide-y divide-slate-200 rounded-lg border border-slate-200 bg-white">
      <FullScoreSection job={job} fullScore={fullScore} />
      <Attempts job={job} attempts={attempts} />
    </div>
  )
}

function Attempts({ job, attempts }: { job: JobListItem; attempts: AttemptItem[] }) {
  if (attempts.length === 0) return null

  return (
    <section aria-label={`Applications for ${job.title}`} className="flex items-baseline gap-6 px-5 py-4">
      <h2>Applications</h2>
      <ul className="min-w-0 flex-1 space-y-3">
        {attempts.map((attempt) => (
          <li key={attempt.id} className="flex flex-wrap items-baseline gap-x-5 gap-y-2">
            <span className="tabular-nums text-slate-600">{formatDateTime(attempt.startedAt)}</span>
            <span className={attempt.outcome === 'Failed' ? 'rounded bg-red-100 px-2 py-0.5 text-xs font-medium text-red-800' : ''}>
              {attempt.outcome ? outcomeLabel[attempt.outcome] : 'Running'}
            </span>
            {attempt.error && <div className="min-w-0 text-slate-600"><JobMessage text={attempt.error} /></div>}
            {attempt.screenshotUrl && (
              <a href={attempt.screenshotUrl} target="_blank" rel="noreferrer" className="ml-auto text-blue-700 hover:underline">
                Screenshot
              </a>
            )}
          </li>
        ))}
      </ul>
    </section>
  )
}

function FullScoreSection({ job, fullScore }: { job: JobListItem; fullScore: FullScoreDetail }) {
  return (
    <section
      aria-label={`Score breakdown for ${job.title}`}
      className="grid grid-cols-[15rem_1fr_1fr] divide-x divide-slate-200 py-5 [&>div]:px-5 [&_ul]:mt-3 [&_ul]:space-y-2 [&_ul]:list-disc [&_ul]:pl-4 [&_ul]:marker:text-slate-400"
    >
      <div>
        <h2>Breakdown</h2>
        <dl className="mt-3 space-y-2">
          {breakdownParts.map(({ key, label }) => (
            <div key={key} className="grid grid-cols-[1fr_auto] items-center gap-y-1">
              <dt>{label}</dt>
              <dd className="font-semibold text-slate-900 tabular-nums">{fullScore.breakdown[key]}</dd>
              <dd aria-hidden="true" className="col-span-2 h-1 rounded-full bg-slate-100">
                <div className="h-full rounded-full bg-slate-600" style={{ width: `${fullScore.breakdown[key]}%` }} />
              </dd>
            </div>
          ))}
        </dl>
      </div>
      <div>
        <h2>Top matches</h2>
        <ul>
          {fullScore.topMatches.map((match) => (
            <li key={match}>{match}</li>
          ))}
        </ul>
      </div>
      <div>
        <h2>Missing skills</h2>
        {fullScore.missingSkills.length === 0 ? (
          <p className="mt-1 text-slate-600">None</p>
        ) : (
          <ul>
            {fullScore.missingSkills.map((skill) => (
              <li key={skill}>{skill}</li>
            ))}
          </ul>
        )}
      </div>
    </section>
  )
}
