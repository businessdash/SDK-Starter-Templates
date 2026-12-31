defmodule BdStarter.Bd.Access do
  @moduledoc """
  Beta sign-up: a beta, early access list or waitlist the business runs from
  its dashboard (Support → Betas & waitlists).

      {:answered, %{"program" => program, "standing" => standing}} =
        Access.program(Bd.client(), "my-beta", conn.req_cookies["bd_session"])

      Access.apply_for(Bd.client(), "my-beta", session, %{"role" => "tester", "note" => "Hello"})

  `standing` is nil when nobody is signed in; its `"status"` is `none` until
  they apply, then `pending`, `approved` or `declined`.
  `/api/bd-auth/access/:program` (`BdStarterWeb.BdAccessController`) is the
  same for pages and apps that ask as JSON.
  """

  alias BdStarter.Bd.Client
  alias BdStarter.Bd.CustomerAuth

  @unavailable "This isn't available just now. Try again in a minute."

  # What an application may carry; anything else is left out.
  @fields ~w(role note source device locale)

  def unavailable, do: @unavailable

  @doc "The program, and where the customer stands. An expired session reads as signed out."
  @spec program(Client.t() | nil, String.t(), String.t() | nil) :: CustomerAuth.answer()
  def program(client, key, session \\ nil) do
    case send_to(client, :get, key, session, nil) do
      {:refused, 401, _, _} when is_binary(session) -> send_to(client, :get, key, nil, nil)
      answer -> answer
    end
  end

  @doc """
  Apply for the signed-in customer. Asking twice is harmless: it answers with
  the first request.
  """
  @spec apply_for(Client.t() | nil, String.t(), String.t() | nil, map()) :: CustomerAuth.answer()
  def apply_for(client, key, session, input \\ %{})

  def apply_for(_client, _key, session, _input) when session in [nil, ""],
    do: {:refused, 401, "session_required", "Sign in before applying."}

  def apply_for(client, key, session, input) do
    body =
      for {field, value} <- input,
          field in @fields,
          is_binary(value),
          value != "",
          into: %{},
          do: {field, value}

    send_to(client, :post, key, session, body)
  end

  defp send_to(nil, _method, _key, _session, _body),
    do: {:refused, 503, "unavailable", @unavailable}

  defp send_to(client, method, key, session, body) do
    path = "auth/access/" <> URI.encode(key, &URI.char_unreserved?/1)
    headers = if session in [nil, ""], do: [], else: [{"x-bd-session", session}]

    case Client.once(client, method, path, body, headers) do
      {:ok, status, %{"program" => %{}} = answer} when status in 200..299 -> {:answered, answer}
      {:ok, status, answer} -> CustomerAuth.refusal(status, answer, @unavailable)
      {:error, _} -> {:refused, 502, "unavailable", @unavailable}
    end
  end
end
