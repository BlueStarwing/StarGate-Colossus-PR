reagent-effect-condition-guidebook-is-humanoid =
    цель { $invert ->
        [true] не гуманоид
       *[false] гуманоид
    }

reagent-effect-condition-guidebook-species =
    вид цели { $invert ->
        [true] не { $species }
       *[false] { $species }
    }
