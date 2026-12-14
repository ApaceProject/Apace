say [apace-event] spider_kill
scoreboard players remove @s ap_bone_spider 1
execute if score @s ap_bone_spider matches 1.. run function apace_challenge_events:ev/bone_spider
