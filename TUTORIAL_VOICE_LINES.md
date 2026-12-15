# Head Wizard tutorial audio

The game loads the supplied MP3s from `Assets/Resources/TutorialVoice/` using their original filenames.

| Section | Audio |
| --- | --- |
| Welcome | `Tutorial_Welcome` |
| Quick Attack | `Tutorial_QuickAttack_Intro`, `Tutorial_QuickAttack_Reminder01`–`03`, `Tutorial_QuickAttack_Success` |
| Eclipse | `Tutorial_Eclipse_Intro`, `Tutorial_Eclipse_Reminder01`–`03`, `Tutorial_Eclipse_Success` |
| Astral Implosion | `Tutorial_Astral_Intro`, `Tutorial_Astral_Reminder01`–`03`, `Tutorial_Astral_Success` |
| Free practice | `Tutorial_Practice_Reminder01`, `Tutorial_Practice_Reminder02` |

The first **Begin** starts the welcome. The next **Begin** can start the trial once Astral's success line has finished. During reminders, use a short standalone voice command such as **Unveil** or **Eclipse of the Seven Skies**. Full sentences and partial speech are filtered while a reminder plays.

In `StaffTrackingTest`, adjust the **Tutorial Wizard Spawn Offset** and **Tutorial Dummy Spawn Offset** transforms to move or rotate the spawns. Place the empties where the wizard’s and dummy’s feet should be. The wizard faces the dummy automatically. The dummy uses its empty’s rotation.
