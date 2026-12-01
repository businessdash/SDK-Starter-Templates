defmodule BdStarter.Bd.Resources.DataModel do
  @moduledoc """
  The org's CUSTOM DATABASE — the tables declared in
  `bd.data-model.config.ts` and pushed with `npm run sync-data-model`.

  Distinct from Site Data collections. Reads need `metadata:read_records` on
  the key; without it the platform answers `available: false` and the client
  returns `{:error, {:access_rejected, …}}`.

  Writes go through `Forms.submit/4` against the generated form — the
  documented create path. There is no direct row-insert API for consumers.

  `object` is the object's `universalIdentifier`, NOT its display name: the
  name can be renamed in the dashboard without breaking this code.

  Row-level security: pass `session_token:` (the signed-in customer's
  `bd_session` cookie) to read AS them, and a table's `rlsPolicies` decide
  which rows they get. Without it, your secret key reads every row.
  """

  alias BdStarter.Bd.Client

  def list(client, object, opts \\ []) do
    Client.get(
      client,
      Client.site_path(client, "data-model/records"),
      [object: object, limit: opts[:limit], cursor: opts[:cursor]],
      session(opts[:session_token])
    )
  end

  @doc """
  Page through everything, returning `{:ok, records}`.

  Bounded at 50 pages so a malformed cursor can't spin forever — a read path
  that never terminates is worse than one that returns a short answer.
  """
  def all(client, object, opts \\ []) do
    {:ok, collect(client, object, opts, nil, [], 0)}
  end

  defp collect(_client, _object, _opts, _cursor, acc, page) when page >= 50, do: acc

  defp collect(client, object, opts, cursor, acc, page) do
    list_opts = [
      limit: Keyword.get(opts, :page_size, 200),
      cursor: cursor,
      session_token: opts[:session_token]
    ]

    case list(client, object, list_opts) do
      {:ok, %{"records" => records} = body} ->
        acc = acc ++ records

        case body["nextCursor"] do
          nil -> acc
          next -> collect(client, object, opts, next, acc, page + 1)
        end

      _ ->
        acc
    end
  end

  defp session(nil), do: []
  defp session(token), do: [{"x-bd-session-token", token}]
end
