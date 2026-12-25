import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { ErrorText, TextInput } from '@/components/form'
import { Repeatable } from '@/components/Repeatable'
import { dangerLink, inputClass, primaryButton, secondaryButton } from '@/components/styles'
import { answerQuestion, createAnswer, deleteAnswer, getAnswers, getQuestions, updateAnswer } from '@/lib/endpoints'
import type { AnswerBankEntry, AnswerInput, QuestionItem } from '@/lib/types'

const listSeparator = '; '

export function AnswerBankSection() {
  const queryClient = useQueryClient()
  const answers = useQuery({ queryKey: ['answers'], queryFn: getAnswers })
  const refresh = () => queryClient.invalidateQueries({ queryKey: ['answers'] })

  return (
    <section className="space-y-5">
      <div>
        <h2 className="font-semibold">Answer bank</h2>
        <p className="text-sm text-slate-600">
          Saved answers for application form questions. Answers you give on Telegram are added here automatically.
        </p>
      </div>
      <OpenQuestions onAnswered={refresh} />
      {answers.isPending ? (
        <p>Loading…</p>
      ) : answers.isError ? (
        <ErrorText error={answers.error} />
      ) : answers.data.length === 0 ? (
        <p className="text-sm text-slate-600">No saved answers yet.</p>
      ) : (
        <ul className="divide-y divide-slate-200">
          {answers.data.map((entry) => (
            <AnswerRow key={entry.id} entry={entry} onChanged={refresh} />
          ))}
        </ul>
      )}
      <NewAnswerForm onCreated={refresh} />
    </section>
  )
}

function OpenQuestions({ onAnswered }: { onAnswered: () => void }) {
  const questions = useQuery({ queryKey: ['questions'], queryFn: getQuestions, refetchInterval: 10_000 })

  if (questions.isPending) return null
  if (questions.isError) return <ErrorText error={questions.error} />
  if (questions.data.length === 0) return null

  return (
    <div aria-label="Open questions" role="region" className="space-y-2 rounded-xl border border-amber-200 bg-amber-50 p-4">
      <h3 className="text-sm font-semibold">Open questions</h3>
      <p className="text-sm text-slate-600">
        LeaveNow stopped these applications at a question it couldn't answer. Your answer is saved below and the job is
        tried again.
      </p>
      <ul className="divide-y divide-amber-200">
        {questions.data.map((question) => (
          <OpenQuestionRow key={question.id} question={question} onAnswered={onAnswered} />
        ))}
      </ul>
    </div>
  )
}

function OpenQuestionRow({ question, onAnswered }: { question: QuestionItem; onAnswered: () => void }) {
  const queryClient = useQueryClient()
  const [answer, setAnswer] = useState('')
  const save = useMutation({
    mutationFn: () => answerQuestion(question.id, answer),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['questions'] })
      onAnswered()
    },
  })
  const label = `Answer to ${question.question}`

  return (
    <li className="space-y-2 py-4 text-sm">
      <div>
        <span className="font-medium">{question.question}</span>
        <span className="text-slate-600">
          {' '}
          ({question.jobTitle}, {question.company})
        </span>
      </div>
      <form
        className="flex flex-col items-start gap-3 sm:flex-row sm:items-end"
        onSubmit={(e) => {
          e.preventDefault()
          save.mutate()
        }}
      >
        {question.kind === 'MultiSelect' ? (
          <select
            multiple
            aria-label={label}
            value={answer === '' ? [] : answer.split(listSeparator)}
            onChange={(e) => setAnswer(Array.from(e.target.selectedOptions, (option) => option.value).join(listSeparator))}
            className={inputClass}
          >
            {question.options.map((option) => (
              <option key={option} value={option}>
                {option}
              </option>
            ))}
          </select>
        ) : question.options.length > 0 ? (
          <select aria-label={label} value={answer} onChange={(e) => setAnswer(e.target.value)} className={inputClass}>
            <option value="">Choose…</option>
            {question.options.map((option) => (
              <option key={option} value={option}>
                {option}
              </option>
            ))}
          </select>
        ) : (
          <input aria-label={label} value={answer} onChange={(e) => setAnswer(e.target.value)} className={inputClass} />
        )}
        <button className={`${primaryButton} settings-action`} disabled={save.isPending || answer.trim() === ''}>
          Save answer
        </button>
      </form>
      {save.isError && <ErrorText error={save.error} />}
    </li>
  )
}

function AnswerRow({ entry, onChanged }: { entry: AnswerBankEntry; onChanged: () => void }) {
  const [answer, setAnswer] = useState(entry.answer)
  const save = useMutation({
    mutationFn: () => updateAnswer(entry.id, { question: entry.question, answer }),
    onSuccess: onChanged,
  })
  const remove = useMutation({ mutationFn: () => deleteAnswer(entry.id), onSuccess: onChanged })

  return (
    <li className="space-y-2 py-4">
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <span className="font-medium">{entry.question}</span>
        <span className="rounded bg-slate-100 px-1.5 text-xs text-slate-600">{entry.source}</span>
        <button type="button" className={`${dangerLink} ml-auto`} onClick={() => remove.mutate()}>
          Delete
        </button>
      </div>
      <div className="flex flex-col items-start gap-3 sm:flex-row sm:items-end">
        <input
          aria-label={`Answer to ${entry.question}`}
          value={answer}
          onChange={(e) => setAnswer(e.target.value)}
          className={inputClass}
        />
        {answer !== entry.answer && (
          <button type="button" className={`${secondaryButton} settings-action`} disabled={save.isPending} onClick={() => save.mutate()}>
            Save
          </button>
        )}
      </div>
      {(save.isError || remove.isError) && <ErrorText error={save.error ?? remove.error} />}
    </li>
  )
}

function NewAnswerForm({ onCreated }: { onCreated: () => void }) {
  const [drafts, setDrafts] = useState<AnswerInput[]>([])
  const [formKey, setFormKey] = useState(0)
  const entries = drafts.filter(({ question, answer }) => question.trim() || answer.trim())
  const incomplete = entries.some(({ question, answer }) => !question.trim() || !answer.trim())
  const create = useMutation({
    mutationFn: async (batch: AnswerInput[]) => {
      // The API accepts one answer at a time. Keep only unsaved rows on failure.
      let saved = 0
      try {
        for (const entry of batch) {
          await createAnswer(entry)
          saved++
        }
      } finally {
        setDrafts(batch.slice(saved))
        setFormKey((version) => version + 1)
        if (saved) onCreated()
      }
    },
  })

  return (
    <form
      className="space-y-4 border-t border-slate-200 pt-5"
      onSubmit={(e) => {
        e.preventDefault()
        if (entries.length && !incomplete && !create.isPending) create.mutate(entries)
      }}
    >
      <fieldset disabled={create.isPending} className="min-w-0">
        <Repeatable<AnswerInput>
          key={formKey}
          inline
          title="New answers"
          items={drafts}
          onChange={(rows) => {
            if (create.isError) create.reset()
            setDrafts(rows)
          }}
          createItem={() => ({ question: '', answer: '' })}
          rowClassName="grid items-end gap-3 sm:grid-cols-[1fr_1fr_2.5rem] sm:gap-5 [&>button]:justify-self-end"
          renderItem={(entry, update) => (
            <>
              <TextInput label="Question" value={entry.question} onChange={(question) => update({ ...entry, question })} />
              <TextInput label="Answer" value={entry.answer} onChange={(answer) => update({ ...entry, answer })} />
            </>
          )}
        />
      </fieldset>
      {entries.length > 0 && (
        <div className="flex flex-wrap items-center gap-3">
          <button className={`${primaryButton} settings-action`} disabled={incomplete || create.isPending}>
            {create.isPending ? 'Saving…' : 'Save answers'}
          </button>
          {incomplete && <p className="text-sm text-slate-600">Fill in both fields for each question.</p>}
        </div>
      )}
      {create.isError && <ErrorText error={create.error} />}
    </form>
  )
}
