defmodule BdStarter.Bd.Api do
  @moduledoc """
  Every call the JS SDK makes, as decoded JSON.

      api = Api.new(client, session_token: token)
      {:ok, invoices} = Api.CustomerPortal.list_invoices(api, unpaid: "true")
      {:ok, job} = Api.CustomerPortal.get_job(api, job_id)

  The functions are generated from the JS SDK (`api/endpoints.generated.ex`)
  and keep its names in snake case: `Api.CustomerPortal.list_invoices/2` here
  is `client.customerPortal.listInvoices` there, so its docs apply. This server
  holds a secret key, so every call is included, staff ones too.

  Prefer a typed resource (`Resources.Portal`, `Resources.Storefront`, …)
  where one exists. This is the layer that guarantees nothing is missing.

  Pass the tokens the calls need and each call sends the right header:
  `:session_token` for anything about a signed-in customer, `:cart_visitor`
  for an anonymous shopper's cart, `:portal_org` to pick one company's portal,
  `:visitor_key` for the consent banner, `:donor_token` (the `bd_donor_token`
  in a donor's emailed link) for their monthly gifts.
  """

  alias BdStarter.Bd.Client

  defstruct [:client, :session_token, :cart_visitor, :portal_org, :visitor_key, :donor_token]

  @type t :: %__MODULE__{
          client: Client.t() | nil,
          session_token: String.t() | nil,
          cart_visitor: String.t() | nil,
          portal_org: String.t() | nil,
          visitor_key: String.t() | nil,
          donor_token: String.t() | nil
        }

  @doc "Every call the JS SDK makes, for `client` with these tokens."
  @spec new(Client.t() | nil, keyword()) :: t()
  def new(client, opts \\ []) do
    %__MODULE__{
      client: client,
      session_token: opts[:session_token],
      cart_visitor: opts[:cart_visitor],
      portal_org: opts[:portal_org],
      visitor_key: opts[:visitor_key],
      donor_token: opts[:donor_token]
    }
  end

  @doc false
  def site_segment(%__MODULE__{client: %{site_id: site_id}}), do: segment(site_id)
  def site_segment(%__MODULE__{client: nil}), do: ""

  @doc false
  def segment(value), do: URI.encode(to_string(value), &URI.char_unreserved?/1)

  # The customer headers a call sends, as the JS SDK names them.
  @headers %{
    session: "x-bd-session-token",
    cart_visitor: "x-bd-cart-visitor",
    portal_org: "x-bd-customer-portal-org",
    visitor_key: "x-bd-visitor",
    auth_session: "x-bd-session",
    donor_token: "x-bd-donor-token"
  }

  @doc false
  def request(%__MODULE__{} = api, method, path, opts) do
    headers =
      opts
      |> Keyword.get(:headers, [])
      |> Enum.flat_map(fn kind ->
        case value(api, kind) do
          value when value in [nil, ""] -> []
          value -> [{Map.fetch!(@headers, kind), value}]
        end
      end)

    Client.call(api.client, method, path,
      query: Keyword.get(opts, :query),
      body: Keyword.get(opts, :body),
      headers: headers
    )
  end

  defp value(api, :session), do: api.session_token
  defp value(api, :auth_session), do: api.session_token
  defp value(api, :cart_visitor), do: api.cart_visitor
  defp value(api, :portal_org), do: api.portal_org
  defp value(api, :visitor_key), do: api.visitor_key
  defp value(api, :donor_token), do: api.donor_token
end
