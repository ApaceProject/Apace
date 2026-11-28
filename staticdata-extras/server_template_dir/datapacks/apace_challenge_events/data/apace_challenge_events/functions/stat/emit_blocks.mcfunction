data modify storage apace_challenge_events:stat stat set value "blocks_placed"
execute store result storage apace_challenge_events:stat n int 1 run scoreboard players get @s ap_st_blocks
function apace_challenge_events:stat/emit with storage apace_challenge_events:stat
scoreboard players set @s ap_st_blocks 0
