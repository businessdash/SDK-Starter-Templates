defmodule BdStarter.Bd.Paywall do
  @moduledoc """
  Keeping a page, or part of one, for customers who've paid. BusinessDash
  decides; this asks, on the server. `BdStarter.Bd.paywall/3` is the way in.

  A yes is kept for five minutes so pages don't ask every time. A no never is:
  someone who has just paid gets in on their next page, without signing out.
  Customers asking the same thing at the same moment share one call.

  `reason` says what let them in (`:plan`, `:unlock`, `:staff`) or kept them
  out: `:sign_in` (nobody is signed in), `:upgrade` (no such plan) or
  `:unavailable` (BusinessDash couldn't say). `href` is where they can do
  something about it: sign-in, or the plans page.
  """

  use GenServer

  alias BdStarter.Bd.{Client, SignInCore}
  alias BdStarter.Bd.Resources.Portal

  @enforce_keys [:allowed, :reason]
  defstruct [:allowed, :reason, :href]

  @type t :: %__MODULE__{allowed: boolean(), reason: atom(), href: String.t() | nil}

  @table :bd_paywall
  @keep_ms :timer.minutes(5)
  @most_kept 5_000

  def start_link(opts), do: GenServer.start_link(__MODULE__, opts, name: __MODULE__)

  @doc """
  Whether the customer holding `token` may see what's kept for `name`: a plan's
  key or id, or an unlock's name; nil means any plan.

  Options: `:return_to` (where sign-in comes back to), `:org_id`, `:fresh` (ask
  even if the answer was yes in the last five minutes), `:sign_in_path` and
  `:plans_path`.
  """
  @spec check(String.t() | nil, String.t() | nil, keyword()) :: t()
  def check(token, name, opts \\ []) do
    case reason(token, name, opts) do
      reason when reason in [:plan, :unlock, :staff] -> %__MODULE__{allowed: true, reason: reason}
      reason -> %__MODULE__{allowed: false, reason: reason, href: href(reason, opts)}
    end
  end

  defp reason(token, _name, _opts) when token in [nil, ""], do: :sign_in

  defp reason(token, name, opts) do
    case Client.new() do
      nil ->
        :unavailable

      client ->
        # Names the site and the customer, so nobody gets another's answer.
        # Hashed, so the token isn't readable in the table.
        asked = {client.base_url, client.site_id, opts[:org_id], token, name}
        key = :crypto.hash(:sha256, :erlang.term_to_binary(asked))

        (!opts[:fresh] && kept(key)) ||
          GenServer.call(__MODULE__, {:ask, key, {client, token, opts[:org_id], name}}, 60_000)
    end
  catch
    # The memory is down or the call took too long: closed.
    :exit, _ -> :unavailable
  end

  defp href(:sign_in, opts) do
    sign_in = opts[:sign_in_path] || "/my-account"

    case SignInCore.safe_next(opts[:return_to]) do
      nil ->
        sign_in

      back ->
        join = if String.contains?(sign_in, "?"), do: "&", else: "?"
        sign_in <> join <> "next=" <> URI.encode(back, &URI.char_unreserved?/1)
    end
  end

  defp href(_reason, opts), do: opts[:plans_path] || "/subscriptions"

  defp ask({client, token, org_id, name}) do
    case Portal.paywall(client, token, org_id, name) do
      {:ok, %{"allowed" => true, "reason" => "unlock"}} -> :unlock
      {:ok, %{"allowed" => true, "reason" => "staff"}} -> :staff
      {:ok, %{"allowed" => true}} -> :plan
      {:ok, %{"allowed" => false}} -> :upgrade
      # A session that has expired is a visitor who has to sign in again.
      {:error, {:http, 401, _}} -> :sign_in
      _ -> :unavailable
    end
  end

  # ── The memory ────────────────────────────────────────────────────────────

  defp kept(key) do
    case :ets.lookup(@table, key) do
      [{^key, reason, until}] -> if now() < until, do: reason
      [] -> nil
    end
  rescue
    # No table: ask instead.
    ArgumentError -> nil
  end

  defp now, do: System.monotonic_time(:millisecond)

  @impl true
  def init(_opts) do
    :ets.new(@table, [:named_table, :protected, :set, read_concurrency: true])
    # key => {the asking process, who is waiting for it}
    {:ok, %{}}
  end

  @impl true
  def handle_call({:ask, key, question}, from, asking) do
    case asking do
      %{^key => {ref, waiting}} ->
        {:noreply, %{asking | key => {ref, [from | waiting]}}}

      _ ->
        {_pid, ref} = spawn_monitor(fn -> exit({:answer, ask(question)}) end)
        {:noreply, Map.put(asking, key, {ref, [from]})}
    end
  end

  @impl true
  def handle_info({:DOWN, ref, :process, _pid, result}, asking) do
    case Enum.find(asking, fn {_key, {asked, _}} -> asked == ref end) do
      {key, {_ref, waiting}} ->
        reason = with {:answer, answer} <- result, do: answer, else: (_ -> :unavailable)
        remember(key, reason)
        Enum.each(waiting, &GenServer.reply(&1, reason))
        {:noreply, Map.delete(asking, key)}

      nil ->
        {:noreply, asking}
    end
  end

  def handle_info(_message, asking), do: {:noreply, asking}

  defp remember(key, reason) when reason in [:plan, :unlock, :staff] do
    if :ets.info(@table, :size) >= @most_kept do
      :ets.select_delete(@table, [{{:_, :_, :"$1"}, [{:"=<", :"$1", now()}], [true]}])
      if :ets.info(@table, :size) >= @most_kept, do: :ets.delete_all_objects(@table)
    end

    :ets.insert(@table, {key, reason, now() + @keep_ms})
  end

  defp remember(key, _reason), do: :ets.delete(@table, key)
end
