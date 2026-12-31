defmodule BdStarterWeb.SubscriptionController do
  use BdStarterWeb, :controller

  alias BdStarter.Bd
  alias BdStarter.Bd.Plans
  alias BdStarter.Bd.Resources.Subscriptions

  def index(conn, params) do
    page =
      case Plans.published() do
        {:ok, plans} -> Plans.page(plans, params["billing"])
        :error -> nil
      end

    render(conn, :index,
      page_title: "Plans",
      main_class: "plans",
      status: params["status"],
      page: page,
      store_nav: true,
      cart_count: BdStarterWeb.CartVisitor.item_count(conn)
    )
  end

  def checkout(conn, %{"id" => id} = params) do
    billing = if params["billing"] == "year", do: %{billing: "year"}, else: %{}
    here = ~p"/subscriptions?#{billing}"

    # BusinessDash checks the ids and takes the amount from the plan, never
    # from here.
    input =
      %{
        successUrl: url(~p"/subscriptions?#{Map.put(billing, :status, "success")}"),
        cancelUrl: url(~p"/subscriptions?#{Map.put(billing, :status, "cancelled")}"),
        priceId: choice(params["choice"], 0),
        bonusPriceId: choice(params["choice"], 1),
        couponCode: present(params["couponCode"])
      }
      |> Map.reject(fn {_k, v} -> is_nil(v) end)

    # A plan belongs to a person: checkout runs as the signed-in customer.
    result =
      case {Bd.client(), session_token(conn)} do
        {_, nil} -> :signed_out
        {nil, _} -> nil
        {client, token} -> Subscriptions.checkout(client, id, input, token)
      end

    case result do
      :signed_out ->
        redirect(conn, to: ~p"/my-account?next=#{here}")

      {:error, {:http, 401, _}} ->
        redirect(conn, to: ~p"/my-account?next=#{here}")

      {:ok, %{"stripeUrl" => stripe_url}} when is_binary(stripe_url) ->
        redirect(conn, external: stripe_url)

      # A coupon that doesn't fit, a plan already held: BusinessDash says why
      # in words the customer can act on.
      {:error, {:http, status, %{"message" => message}}}
      when status < 500 and is_binary(message) ->
        conn |> put_flash(:error, message) |> redirect(to: here)

      _ ->
        conn
        |> put_flash(:error, "We couldn't start your checkout. Please try again in a minute.")
        |> redirect(to: here)
    end
  end

  defp present(value) when is_binary(value) do
    case String.trim(value) do
      "" -> nil
      trimmed -> trimmed
    end
  end

  defp present(_), do: nil

  # `choice` is a price id, or "price id|bonus price id".
  defp choice(value, index) when is_binary(value),
    do: value |> String.split("|", parts: 2) |> Enum.at(index) |> present()

  defp choice(_, _), do: nil

  defp session_token(conn) do
    conn = fetch_cookies(conn)

    case conn.cookies[Application.get_env(:bd_starter, :bd_session_cookie, "bd_session")] do
      value when is_binary(value) and value != "" -> value
      _ -> nil
    end
  end
end
