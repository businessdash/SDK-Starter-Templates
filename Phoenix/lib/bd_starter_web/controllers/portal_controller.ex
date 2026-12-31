defmodule BdStarterWeb.PortalController do
  use BdStarterWeb, :controller

  alias BdStarter.Bd
  alias BdStarter.Bd.Auth
  alias BdStarter.Bd.CustomerAuth
  alias BdStarter.CustomerAccount

  @doc """
  Customer portal. Everything here is per-customer, so nothing is cached — a
  cached portal read would serve one customer's jobs to the next.
  """
  def index(conn, params) do
    # Where a page that sent the visitor here (a quiz for invited accounts) wants them back.
    next = BdStarter.Bd.SignInCore.safe_next(params["next"])

    case session(conn) do
      nil ->
        # The business's own sign-in screen, right here (BdStarterWeb.SignInLive).
        conn
        |> no_store()
        |> render(:sign_in,
          next: next,
          start: if(params["start"] == "create", do: "createAccount", else: "signIn"),
          # Back from a provider that didn't finish.
          problem:
            if(params["bd_oauth_error"],
              do: present(params["bd_oauth_message"]) || "Sign-in didn't finish. Try again."
            )
        )

      _session when next != nil ->
        redirect(conn, to: next)

      session ->
        dashboard(conn, session, result: params["plan"])
    end
  end

  @doc """
  The sign-in screen's finished sign-in: a LiveView can't set a cookie, so it
  submits the session here, encrypted and good for a minute, and this sets the
  httpOnly `bd_session` cookie.
  """
  def sign_in_handoff(conn, params) do
    case BdStarterWeb.SignInLive.open_handoff(params["token"] || "") do
      {:ok, token, age} ->
        next = BdStarter.Bd.SignInCore.safe_next(params["next"]) || ~p"/my-account"
        conn |> CustomerAuth.put_session_cookie(token, age) |> redirect(to: next)

      :error ->
        redirect(conn, to: ~p"/my-account")
    end
  end

  @doc """
  Cancels the plan at the end of the paid period, or takes the cancel back.
  `?plan=` says what happened, because the stored status lags until the payment
  provider confirms.
  """
  def change_plan(conn, params) do
    case session(conn) do
      nil ->
        redirect(conn, to: ~p"/my-account")

      session ->
        intent = params["intent"]

        result =
          case Bd.portal_change_plan(token(conn), Map.get(session, "organizationId"), intent) do
            nil -> "error"
            _ when intent == "cancel" -> "cancelled"
            _ -> "resumed"
          end

        redirect(conn, to: ~p"/my-account?plan=#{result}")
    end
  end

  @doc "A review of the business, or of one of the customer's jobs (`jobId`)."
  def submit_review(conn, params) do
    with %{} = session <- session(conn),
         {:ok, review} <- CustomerAccount.review(params),
         {:sent, %{}} <-
           {:sent, Bd.portal_review(token(conn), Map.get(session, "organizationId"), review)} do
      conn
      |> put_flash(:info, CustomerAccount.review_sent())
      |> redirect(to: ~p"/my-account")
    else
      nil -> redirect(conn, to: ~p"/my-account")
      {:error, message} -> refused(conn, params, message)
      {:sent, nil} -> refused(conn, params, CustomerAccount.review_failed())
    end
  end

  # The page again, with what they wrote still in its form.
  defp refused(conn, params, message) do
    draft = %{
      error: message,
      job_id: written(params["jobId"]),
      rating: written(params["rating"]),
      title: written(params["title"]),
      body: written(params["body"])
    }

    conn |> put_status(422) |> dashboard(session(conn), draft: draft)
  end

  defp dashboard(conn, session, opts) do
    token = token(conn)
    org_id = Map.get(session || %{}, "organizationId")

    conn
    |> no_store()
    |> render(:index,
      user: Map.get(session || %{}, "user") || %{},
      plan_section:
        CustomerAccount.plan_section(
          Bd.portal_subscription(token, org_id),
          Keyword.get(opts, :result)
        ),
      work: CustomerAccount.work(Bd.portal_work(token, org_id)),
      draft: Keyword.get(opts, :draft)
    )
  end

  defp no_store(conn), do: put_resp_header(conn, "cache-control", "no-store, private")

  defp written(value) when is_binary(value), do: value
  defp written(_), do: ""

  defp session(conn) do
    case Bd.client() do
      nil -> nil
      client -> Auth.session(client, token(conn))
    end
  end

  defp token(conn) do
    conn = fetch_cookies(conn)
    cookie = Application.get_env(:bd_starter, :bd_session_cookie, "bd_session")

    case conn.cookies[cookie] do
      value when is_binary(value) and value != "" -> value
      _ -> nil
    end
  end

  defp present(value) when is_binary(value) and value != "", do: value
  defp present(_), do: nil
end
