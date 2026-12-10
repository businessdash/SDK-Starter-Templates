defmodule BdStarterWeb.SubscriptionHTML do
  @moduledoc false
  use BdStarterWeb, :html

  embed_templates "subscription_html/*"

  @doc "\"/month\", \"/3 months\", or \" once\" for a one-time price."
  def per(%{"kind" => "one_time"}), do: " once"

  def per(%{"interval" => interval, "intervalCount" => count})
      when is_integer(count) and count > 1,
      do: "/#{count} #{interval}s"

  def per(%{"interval" => interval}) when is_binary(interval), do: "/#{interval}"
  def per(_), do: ""

  def months(1), do: "1 month"
  def months(n), do: "#{n} months"
end
