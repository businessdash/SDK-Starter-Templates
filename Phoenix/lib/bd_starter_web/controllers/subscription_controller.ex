defmodule BdStarterWeb.SubscriptionController do
  use BdStarterWeb, :controller

  alias BdStarter.Bd
  alias BdStarter.Bd.Resources.Subscriptions

  def index(conn, params) do
    render(conn, :index,
      page_title: "Plans",
      status: params["status"],
      plans: Bd.subscription_plans(),
      store_nav: true,
      cart_count: BdStarterWeb.CartVisitor.item_count(conn)
    )
  end

  def checkout(conn, %{"id" => id} = params) do
    input =
      %{
        successUrl: url(~p"/subscriptions") <> "?status=success",
        cancelUrl: url(~p"/subscriptions") <> "?status=cancelled",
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
        conn
        |> put_flash(:error, "Sign in to subscribe.")
        |> redirect(to: ~p"/my-account")

      {:ok, %{"stripeUrl" => stripe_url}} ->
        redirect(conn, external: stripe_url)

      # A coupon that doesn't fit, a plan already held: BusinessDash says why
      # in words the customer can act on.
      {:error, {:http, status, %{"message" => message}}}
      when status < 500 and is_binary(message) ->
        conn
        |> put_flash(:error, message)
        |> redirect(to: ~p"/subscriptions")

      _ ->
        conn
        |> put_flash(:error, "Could not start checkout.")
        |> redirect(to: ~p"/subscriptions")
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
