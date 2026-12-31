<?php

namespace App\Bd;

use Illuminate\Support\Facades\Blade;
use Illuminate\Support\ServiceProvider;

/** Adds `@paywall('pro') … @else … @endpaywall` to Blade. */
final class BdServiceProvider extends ServiceProvider
{
    public function boot(): void
    {
        Blade::if('paywall', static fn (?string $name = null) => Bd::paywall($name)->allowed);
    }
}
