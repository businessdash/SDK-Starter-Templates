defmodule BdStarter.OAuthProvidersTest do
  # BD_OAUTH_PROVIDERS: which "Continue with …" buttons the site shows.
  use ExUnit.Case, async: true

  alias BdStarter.Bd.SignInCore

  test "reads a setting in the screen's order" do
    assert SignInCore.parse_providers("google, apple,DISCORD") == ["apple", "google", "discord"]
    assert SignInCore.parse_providers("github myspace") == ["github"]

    assert SignInCore.parse_providers("vercel, Microsoft linkedin,slack xero") == []
  end

  test "every provider has a label" do
    assert SignInCore.providers() == ~w(apple google github discord)

    for id <- SignInCore.providers() do
      assert SignInCore.continue_with(id) =~ "Continue with "
    end
  end

  test "unset or empty is none" do
    for off <- [nil, "", "none", " , "] do
      assert SignInCore.parse_providers(off) == []
    end
  end
end
