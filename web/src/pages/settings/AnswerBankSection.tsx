import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { ErrorText, TextInput } from '@/components/form'
import { card, dangerLink, inputClass, primaryButton, secondaryButton } from '@/components/styles'
import { createAnswer, deleteAnswer, getAnswers, updateAnswer } from '@/lib/endpoints'
import type { AnswerBankEntry } from '@/lib/types'

export function AnswerBankSection() {
  const queryClient = useQueryClient()
  const answers = useQuery({ queryKey: ['answers'], queryFn: getAnswers })
  const refresh = () => queryClient.invalidateQueries({ queryKey: ['answers'] })

  return (
    <section className={`${card} space-y-3`}>
      <div>
        <h2 className="font-semibold">Answer bank</h2>
        <p className="text-sm text-slate-600">
          Saved answers for application form questions. Answers you give on Telegram are added here automatically.
        </p>
      </div>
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

function AnswerRow({ entry, onChanged }: { entry: AnswerBankEntry; onChanged: () => void }) {
  const [answer, setAnswer] = useState(entry.answer)
  const save = useMutation({
    mutationFn: () => updateAnswer(entry.id, { question: entry.question, answer }),
    onSuccess: onChanged,
  })
  const remove = useMutation({ mutationFn: () => deleteAnswer(entry.id), onSuccess: onChanged })

  return (
    <li className="space-y-1 py-3">
      <div className="flex items-center gap-2 text-sm">
        <span className="font-medium">{entry.question}</span>
        <span className="rounded bg-slate-100 px-1.5 text-xs text-slate-600">{entry.source}</span>
        <button type="button" className={`${dangerLink} ml-auto`} onClick={() => remove.mutate()}>
          Delete
        </button>
      </div>
      <div className="flex items-end gap-2">
        <input
          aria-label={`Answer to ${entry.question}`}
          value={answer}
          onChange={(e) => setAnswer(e.target.value)}
          className={inputClass}
        />
        {answer !== entry.answer && (
          <button type="button" className={secondaryButton} disabled={save.isPending} onClick={() => save.mutate()}>
            Save
          </button>
        )}
      </div>
      {(save.isError || remove.isError) && <ErrorText error={save.error ?? remove.error} />}
    </li>
  )
}

function NewAnswerForm({ onCreated }: { onCreated: () => void }) {
  const [question, setQuestion] = useState('')
  const [answer, setAnswer] = useState('')
  const create = useMutation({
    mutationFn: createAnswer,
    onSuccess: () => {
      setQuestion('')
      setAnswer('')
      onCreated()
    },
  })

  return (
    <form
      className="space-y-2 border-t border-slate-200 pt-3"
      onSubmit={(e) => {
        e.preventDefault()
        create.mutate({ question, answer })
      }}
    >
      <div className="grid gap-2 sm:grid-cols-2">
        <TextInput label="Question" value={question} onChange={setQuestion} />
        <TextInput label="Answer" value={answer} onChange={setAnswer} />
      </div>
      <button className={primaryButton} disabled={create.isPending}>
        Add answer
      </button>
      {create.isError && <ErrorText error={create.error} />}
    </form>
  )
}
