import { parseMentions } from './mentions'

type Props = {
  text: string
  names: Map<string, string>
  myUserId: string
}

export function MessageText({ text, names, myUserId }: Props) {
  return (
    <>
      {parseMentions(text).map((part, index) =>
        part.kind === 'text' ? (
          <span key={index}>{part.text}</span>
        ) : (
          <span key={index} className={`mention${part.userId === myUserId ? ' mention--me' : ''}`}>
            @{names.get(part.userId) ?? 'unknown member'}
          </span>
        ),
      )}
    </>
  )
}
