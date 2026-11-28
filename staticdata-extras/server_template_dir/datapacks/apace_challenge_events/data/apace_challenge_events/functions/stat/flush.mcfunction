scoreboard players set #tick ap_st_clock 0
execute as @a run function apace_challenge_events:stat/collect_tools
execute as @a[scores={ap_st_blocks=1..}] run function apace_challenge_events:stat/emit_blocks
execute as @a[scores={ap_st_tools=1..}] run function apace_challenge_events:stat/emit_tools
execute as @a[scores={ap_st_mobs=1..}] run function apace_challenge_events:stat/emit_mobs
