"use client";
import {useActionState} from "react";
import {prepareCustomerMembership} from "./actions";
import ui from "./LivePanel.module.css";
export function MembershipPrepareForm({applicationId,planId,revision}:{applicationId:string;planId:string;revision:number}){
 const [state,action,pending]=useActionState(prepareCustomerMembership,{ok:false,message:""});
 return <form action={action}><input type="hidden" name="applicationId" value={applicationId}/><input type="hidden" name="planId" value={planId}/><input type="hidden" name="revision" value={revision}/><label className={ui.draftConsent}><input name="confirm" type="checkbox" value="yes" required/><span>انتخاب این طرح عضویت را تأیید می‌کنم.</span></label><button className={ui.primary} disabled={pending}>انتخاب طرح عضویت</button>{state.message&&<p role="status">{state.message}</p>}</form>;
}
