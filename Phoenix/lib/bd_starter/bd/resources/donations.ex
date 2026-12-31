defmodule BdStarter.Bd.Resources.Donations do
  @moduledoc """
  One-time and monthly gifts, paid on the org's own Stripe account. Needs a
  key holding `donations:give`.

  `page/1` returns the giving page — presets, which frequencies are offered,
  the minimum, and the tax statement the receipt will carry. `start_checkout/2`
  returns a Stripe Checkout URL under `"url"`; redirect with a 303.

  The gift is recorded, the donor added as a contact and the receipt emailed
  by BusinessDash once Stripe confirms — nothing to call after the redirect.
  """

  alias BdStarter.Bd.Client

  @doc """
  The giving page. Check `"unavailable"` (nil when gifts can be taken) before
  showing a form. Amounts are integer cents.
  """
  def page(client), do: Client.get(client, "donations")

  @doc """
  Start a gift.

  `input` keys: `"amountCents"` (integer, before any covered fee),
  `"frequency"` (`"one_time"` | `"monthly"`), `"donor"`
  (`%{"name" => …, "email" => …}`), and optionally `"coverFees"`,
  `"message"`, `"successUrl"`, `"cancelUrl"`. Return URLs must be on one of
  the org's verified domains; omit both to use the hosted give page.

  Errors with a 409 (`donations_unavailable`) when giving is off or payments
  aren't ready, and a 400 when the amount, frequency or a return URL isn't
  allowed.
  """
  def start_checkout(client, input) when is_map(input),
    do: Client.post(client, "donations/checkout", input)

  # ── Monthly gifts, managed by the donor ──────────────────────────────────

  @doc """
  The donor's monthly gifts with this org, live ones first: `{:ok, [gift]}`.

  `donor` is `{:manage_token, token}` (the `bd_donor_token` query parameter
  on the private link BusinessDash emails the donor) or
  `{:session, session_token}` for a signed-in customer, matched by their
  account's email. Each gift has `"id"`, `"status"` (`"active"` | `"paused"`
  | `"past_due"` | `"ended"`), `"amountCents"`, `"coveredFeeCents"`,
  `"totalAmountCents"`, `"currency"`, `"nextGiftAt"`, `"pause"`
  (`"since"`, `"resumesOn"`), `"startedAt"` and `"endedAt"`. A 401
  (`link_expired` / `signed_out`) without a valid donor.
  """
  def recurring_gifts(client, donor) do
    with {:ok, %{"gifts" => gifts}} <-
           Client.get(client, "donations/recurring", [], donor_headers(donor)) do
      {:ok, gifts}
    end
  end

  @doc """
  Email the donor a private link to manage their gifts, valid 24 hours.
  Succeeds whether or not the address gives. `manage_url` (on a verified
  domain) sends them to your page with `?bd_donor_token=…`; nil uses the
  hosted page.
  """
  def request_manage_link(client, email, manage_url \\ nil) do
    body =
      if manage_url,
        do: %{"email" => email, "manageUrl" => manage_url},
        else: %{"email" => email}

    Client.post(client, "donations/recurring/manage-link", body)
  end

  @doc """
  Pause a gift: `months` 1, 2 or 3 skips that many gifts and restarts on its
  own (the donor is emailed a few days before); nil pauses until resumed.
  Nothing is charged while paused.
  """
  def pause(client, donor, gift_id, months) when months in [1, 2, 3, nil] do
    # `"months" => nil` is sent on purpose: it means "until resumed".
    Client.post(client, gift_path(gift_id, "pause"), %{"months" => months}, donor_headers(donor))
  end

  @doc "Restart a paused gift now; the next one goes out on its usual day."
  def resume(client, donor, gift_id),
    do: Client.post(client, gift_path(gift_id, "resume"), nil, donor_headers(donor))

  @doc """
  Change the monthly gift (before any covered fee). It applies from the next
  gift; nothing is charged or prorated now. A 400 outside the page's limits.
  """
  def change_amount(client, donor, gift_id, amount_cents, cover_fees \\ false)
      when is_integer(amount_cents) and is_boolean(cover_fees) do
    Client.post(
      client,
      gift_path(gift_id, "amount"),
      %{"amountCents" => amount_cents, "coverFees" => cover_fees},
      donor_headers(donor)
    )
  end

  @doc "End a gift now: nothing more is charged."
  def end_gift(client, donor, gift_id),
    do: Client.post(client, gift_path(gift_id, "end"), nil, donor_headers(donor))

  defp gift_path(gift_id, action),
    do: "donations/recurring/" <> URI.encode(gift_id, &URI.char_unreserved?/1) <> "/" <> action

  defp donor_headers({:manage_token, token}) when is_binary(token),
    do: [{"x-bd-donor-token", token}]

  defp donor_headers({:session, token}) when is_binary(token), do: [{"x-bd-session", token}]

  @doc """
  What "cover the fees" adds to a gift — the same cents the checkout charges.
  Pass the page's `"coverFee"` map:
  `ceil((amount + fixedCents) * 10000 / (10000 - rateBps)) - amount`.
  """
  def cover_fee_cents(amount_cents, %{"rateBps" => rate, "fixedCents" => fixed})
      when is_integer(amount_cents) and amount_cents > 0 and rate < 10_000 do
    gross = Float.ceil((amount_cents + fixed) * 10_000 / (10_000 - rate)) |> trunc()
    gross - amount_cents
  end

  def cover_fee_cents(_amount_cents, _cover_fee), do: 0
end
