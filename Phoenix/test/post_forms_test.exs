defmodule BdStarterWeb.PostFormsTest do
  @moduledoc """
  Replays `post-forms-parity.json`: a post's safe HTML, and where the SDK's
  `splitPostForms` cuts it. The Laravel and Vapor starters replay the same file.
  """
  use ExUnit.Case, async: true

  import BdStarter.Parity

  alias BdStarterWeb.PostForms

  test "split/1 cuts a post where the SDK does" do
    for c <- fixtures("post-forms-parity.json")["cases"] do
      assert PostForms.split(c["input"]) == c["parts"]
    end
  end
end
