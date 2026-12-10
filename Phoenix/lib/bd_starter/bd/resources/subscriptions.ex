defmodule BdStarter.Bd.Resources.Subscriptions do
  @moduledoc "Subscription plans + the Stripe checkout hand-off for one."

  alias BdStarter.Bd.Client

  def list(client), do: Client.get(client, "subscriptions")
  def get(client, id), do: Client.get(client, "subscriptions/#{enc(id)}")

  @doc """
  Every plan for sale with all its ways to pay: `prices` (monthly, annual,
  lifetime...), each price's `bonuses` and `promotion`, `trialDays` and
  `planGroup`.
  """
  def plans(client), do: Client.get(client, "subscriptions", include: "prices")

  @doc """
  Start checkout for the signed-in customer. BusinessDash refuses one without
  their session token (401 `auth_required`): a plan belongs to a person.
  `input` takes successUrl, cancelUrl, customerEmail, priceId, bonusPriceId
  and couponCode.
  """
  def checkout(client, id, input, session_token),
    do:
      Client.post(
        client,
        "subscriptions/#{enc(id)}/checkout",
        input,
        [{"x-bd-session-token", session_token}]
      )

  defp enc(v), do: URI.encode(to_string(v), &URI.char_unreserved?/1)
end
